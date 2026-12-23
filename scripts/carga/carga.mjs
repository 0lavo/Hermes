#!/usr/bin/env node
// Testes de carga e desempenho (T25 / issue #50).
// Sem dependências externas: usa fetch e WebSocket nativos do Node.js.
// Corre contra a stack isolada hermes-carga.
// Exemplo: node scripts/carga/carga.mjs --estudantes 200

import { mkdir, writeFile } from 'node:fs/promises';
import { cpus, platform, release, totalmem } from 'node:os';
import { dirname } from 'node:path';

const OBJETIVOS = {
  rnf01Ms: 2000,
  rnf07Estudantes: 200,
  rnf08Ms: 3000,
};

const opcoes = lerArgumentos(process.argv.slice(2));

if (opcoes.ajuda) {
  mostrarAjuda();
  process.exit(0);
}

const inicioGeral = performance.now();
const base = opcoes.url.replace(/\/+$/, '');
const wsBase = base.replace(/^http/, 'ws');
const senha = opcoes.senha;
const emailDono = 'dono.carga@hermes.pt';
const emailsAlunos = Array.from({ length: opcoes.estudantes }, (_, i) => `carga${i}@hermes.pt`);

const relatorio = {
  data: new Date().toISOString(),
  ambiente: {
    url: base,
    node: process.version,
    plataforma: `${platform()} ${release()}`,
    cpus: cpus().length,
    memoriaGiB: Number((totalmem() / 1024 ** 3).toFixed(1)),
  },
  parametros: {
    estudantes: opcoes.estudantes,
    concorrencia: opcoes.concorrencia,
    rnf01Ms: OBJETIVOS.rnf01Ms,
    rnf07Estudantes: OBJETIVOS.rnf07Estudantes,
    rnf08Ms: OBJETIVOS.rnf08Ms,
    rede4gMbps: opcoes.rede4gMbps,
    rede4gRttMs: opcoes.rede4gRttMs,
  },
  resultados: {},
  objetivos: {},
};

async function executar() {
  console.log(`Hermes — testes de carga (${opcoes.estudantes} alunos) contra ${base}`);

  // 1. Carga inicial do frontend (RNF08), medida sem browser: tamanho real dos ficheiros
  //    servidos pelo Caddy e estimativa para 4G com latência e débito configuráveis.
  relatorio.resultados.cargaInicial = await medirCargaInicial(base, opcoes);
  const estimado4gMs = relatorio.resultados.cargaInicial.estimado4gMs;
  console.log(
    `Carga inicial: ${(relatorio.resultados.cargaInicial.bytesTotal / 1024).toFixed(1)} KiB, ` +
      `estimativa 4G = ${estimado4gMs === null ? 'indisponível' : `${estimado4gMs} ms`}`,
  );

  // 2. Autenticação. O limite de login é por IP (120/min), por isso os logins são feitos
  //    com espera pelo Retry-After quando a API responde 429.
  const loginDono = await autenticar(emailDono, senha);
  const tokensAlunos = await autenticarMuitos(emailsAlunos, senha, opcoes.concorrencia);
  const alunos = emailsAlunos.map((email, i) => ({ email, token: tokensAlunos[i].token }));
  relatorio.resultados.login = resumirAutenticacao(tokensAlunos);

  // 3. Preparar uma sala ativa com o dono.
  const sala = await criarSalaAtiva(loginDono.token);
  console.log(`Sala ${sala.code} criada e iniciada.`);

  // 4. RNF07: os alunos entram e ligam-se ao hub em simultâneo.
  relatorio.resultados.join = await entrarAlunos(sala.code, alunos, opcoes.concorrencia);

  const clientes = [
    { nome: 'dono', token: loginDono.token },
    ...alunos.map((aluno, i) => ({ nome: `aluno-${i}`, token: aluno.token })),
  ];
  const ligacao = await ligarClientes(wsBase, sala.code, clientes, opcoes.concorrencia);
  relatorio.resultados.hub = ligacao.resumo;

  const ligados = ligacao.clientes;
  const alunosSimultaneos = ligados.filter((c) => c.ligado && c.nome.startsWith('aluno-')).length;
  console.log(`Hub: ${alunosSimultaneos} alunos ligados em simultâneo (${alunos.length} tentados).`);

  const destinatarios = { ligados, total: clientes.length };
  try {
    const perguntas = await criarPerguntas(sala.code, alunos, destinatarios, opcoes);
    relatorio.resultados.perguntas = perguntas.resumo;
    relatorio.resultados.votos = await votar(sala.code, alunos, perguntas.ids, destinatarios, opcoes);
    ligacao.resumo.ligadosNoFim = ligados.filter((c) => c.ligado).length;
    ligacao.resumo.desligadosDuranteTeste = ligados.filter((c) => !c.ligado).map((c) => c.nome);
  } finally {
    for (const cliente of ligados) cliente.fechar();
  }

  const fases = [relatorio.resultados.perguntas, relatorio.resultados.votos];
  const maximos = fases.map((fase) => fase.eventos.latenciaMs.max).filter((ms) => ms !== null);
  relatorio.objetivos = {
    RNF01: {
      descricao: 'Atualização em tempo real até 2 s',
      limiarMs: OBJETIVOS.rnf01Ms,
      valorMs: maximos.length ? Math.max(...maximos) : null,
      cumprido: relatorio.resultados.join.ok === alunos.length &&
        ligacao.resumo.ligadosNoFim === clientes.length &&
        fases.every((fase) => fase.ok === fase.total &&
          fase.eventos.recebidosTodos && fase.eventos.foraDoLimiar === 0),
    },
    RNF07: {
      descricao: 'Pelo menos 200 utilizadores simultâneos por sala',
      minimo: OBJETIVOS.rnf07Estudantes,
      alunosSimultaneos,
      capacidadeDemonstrada: alunosSimultaneos >= OBJETIVOS.rnf07Estudantes,
      validacaoIntegral: false,
    },
    RNF08: {
      descricao: 'Carregamento inicial inferior a 3 s em 4G',
      limiarMs: OBJETIVOS.rnf08Ms,
      estimado4gMs,
      estimativaAbaixoDoLimiar: estimado4gMs !== null && estimado4gMs < OBJETIVOS.rnf08Ms,
      validacaoIntegral: false,
    },
  };
  relatorio.duracaoTotalMs = Math.round(performance.now() - inicioGeral);

  await guardarRelatorio(relatorio, opcoes.saida);
  imprimirResumo(relatorio);

  const { RNF01, RNF07, RNF08 } = relatorio.objetivos;
  process.exitCode = RNF01.cumprido && RNF07.capacidadeDemonstrada && RNF08.estimativaAbaixoDoLimiar ? 0 : 1;
}

// ---------- Argumentos e utilidades ----------

function lerArgumentos(argv) {
  const opcoes = {
    url: 'http://127.0.0.1:8081',
    estudantes: 200,
    concorrencia: 20,
    senha: 'HermesCarga2026',
    saida: 'test-results/carga.json',
    rede4gMbps: 10,
    rede4gRttMs: 50,
    ajuda: false,
  };

  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    const valor = () => {
      if (i + 1 >= argv.length) throw new Error(`Falta o valor de ${arg}`);
      return argv[++i];
    };
    switch (arg) {
      case '--url':
        opcoes.url = valor();
        break;
      case '--estudantes':
        opcoes.estudantes = numeroInteiro(valor(), arg, 1);
        break;
      case '--concorrencia':
        opcoes.concorrencia = numeroInteiro(valor(), arg, 1);
        break;
      case '--senha':
        opcoes.senha = valor();
        break;
      case '--saida':
        opcoes.saida = valor();
        break;
      case '--4g-mbps':
        opcoes.rede4gMbps = numeroInteiro(valor(), arg, 1);
        break;
      case '--4g-rtt-ms':
        opcoes.rede4gRttMs = numeroInteiro(valor(), arg, 0);
        break;
      case '--ajuda':
      case '-h':
        opcoes.ajuda = true;
        break;
      default:
        throw new Error(`Opção desconhecida: ${arg}`);
    }
  }

  return opcoes;
}

function numeroInteiro(valor, nome, minimo) {
  const n = Number(valor);
  if (!Number.isInteger(n) || n < minimo) {
    throw new Error(`${nome} tem de ser um inteiro >= ${minimo}`);
  }
  return n;
}

function mostrarAjuda() {
  console.log(`Uso: node scripts/carga/carga.mjs [opções]

  --url URL             Endereço da stack de carga (por defeito http://127.0.0.1:8081)
  --estudantes N        Número de alunos em simultâneo (por defeito 200)
  --concorrencia N      Pedidos/ligações em paralelo (por defeito 20)
  --senha SENHA         Password das contas semeadas (por defeito HermesCarga2026)
  --saida FICHEIRO      Relatório JSON (por defeito test-results/carga.json)
  --4g-mbps N           Débito 4G usado na estimativa do RNF08 (por defeito 10)
  --4g-rtt-ms N         Latência 4G usada na estimativa do RNF08 (por defeito 50)`);
}

function sleep(ms) {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

async function mapPool(itens, limite, fn) {
  const resultados = new Array(itens.length);
  let proximo = 0;
  const trabalhadores = Array.from({ length: Math.min(limite, itens.length) }, async () => {
    while (true) {
      const indice = proximo++;
      if (indice >= itens.length) return;
      resultados[indice] = await fn(itens[indice], indice);
    }
  });
  await Promise.all(trabalhadores);
  return resultados;
}

function percentil(valores, q) {
  if (valores.length === 0) return null;
  const ordenados = [...valores].sort((a, b) => a - b);
  const indice = Math.min(ordenados.length - 1, Math.max(0, Math.ceil(q * ordenados.length) - 1));
  return Number(ordenados[indice].toFixed(1));
}

function resumirTempos(valores) {
  return {
    n: valores.length,
    p50: percentil(valores, 0.5),
    p95: percentil(valores, 0.95),
    p99: percentil(valores, 0.99),
    max: percentil(valores, 1),
    media: valores.length
      ? Number((valores.reduce((s, v) => s + v, 0) / valores.length).toFixed(1))
      : null,
  };
}

async function pedidoHttp(metodo, caminho, { token, corpo, timeoutMs = 30000 } = {}) {
  const cabecalhos = { Accept: 'application/json' };
  if (corpo !== undefined) cabecalhos['Content-Type'] = 'application/json';
  if (token) cabecalhos.Authorization = `Bearer ${token}`;
  const inicio = performance.now();
  try {
    const resposta = await fetch(base + caminho, {
      method: metodo,
      headers: cabecalhos,
      body: corpo === undefined ? undefined : JSON.stringify(corpo),
      signal: AbortSignal.timeout(timeoutMs),
    });
    const texto = await resposta.text();
    const ms = performance.now() - inicio;
    let json = null;
    try {
      json = texto ? JSON.parse(texto) : null;
    } catch {
      json = null;
    }
    return {
      status: resposta.status,
      ok: resposta.ok,
      json,
      texto,
      ms,
      retryAfter: Number(resposta.headers.get('retry-after')) || 0,
    };
  } catch (erro) {
    return {
      status: 0,
      ok: false,
      json: null,
      texto: erro.message,
      ms: performance.now() - inicio,
      retryAfter: 0,
    };
  }
}

// ---------- Carga inicial (RNF08) ----------

async function medirCargaInicial(urlBase, opts) {
  const inicio = performance.now();
  const respostaHtml = await fetch(`${urlBase}/`, { signal: AbortSignal.timeout(30000) });
  if (!respostaHtml.ok) throw new Error(`GET / devolveu ${respostaHtml.status}`);
  const html = await respostaHtml.text();
  const bytesHtml = Buffer.byteLength(html);
  const assets = [...html.matchAll(/(?:src|href)="(\/[^"]+)"/g)]
    .map((m) => m[1])
    .filter((caminho, i, lista) => !caminho.startsWith('//') && lista.indexOf(caminho) === i);

  let bytesAssets = 0;
  const detalheAssets = [];
  const assetsEmFalta = [];
  for (const asset of assets) {
    const resposta = await fetch(urlBase + asset, { signal: AbortSignal.timeout(30000) });
    if (!resposta.ok) {
      assetsEmFalta.push({ ficheiro: asset, status: resposta.status });
      continue;
    }
    const bytes = (await resposta.arrayBuffer()).byteLength;
    bytesAssets += bytes;
    detalheAssets.push({ ficheiro: asset, bytes });
  }
  const msLocal = Math.round(performance.now() - inicio);

  // Um RTT para o HTML, outro para pedir os ficheiros referenciados diretamente,
  // mais a transferência dos bytes ao débito indicado (ligação partilhada).
  const bytesTotal = bytesHtml + bytesAssets;
  const taxaBytesPorSegundo = (opts.rede4gMbps * 1e6) / 8;
  const estimado4gMs = Math.round(
    2 * opts.rede4gRttMs + (bytesTotal / taxaBytesPorSegundo) * 1000,
  );

  return {
    bytesHtml,
    bytesAssets,
    bytesTotal,
    assets: detalheAssets,
    assetsEmFalta,
    msLocal,
    estimado4gMs: assetsEmFalta.length ? null : estimado4gMs,
    pressupostos: {
      rttMs: opts.rede4gRttMs,
      debitoMbps: opts.rede4gMbps,
      nota: 'Estimativa sem browser (sem parse, execução de JS nem render).',
    },
  };
}

// ---------- Autenticação ----------

async function autenticar(email, senha) {
  for (let tentativa = 1; tentativa <= 10; tentativa++) {
    const r = await pedidoHttp('POST', '/api/auth/login', { corpo: { email, password: senha } });
    if (r.ok && r.json?.token) return { email, token: r.json.token, ms: r.ms, tentativas: tentativa };
    if (r.status === 429) {
      const espera = (r.retryAfter || 5) + 0.5;
      await sleep(espera * 1000);
      continue;
    }
    throw new Error(`Login de ${email} falhou (${r.status}): ${r.texto}`);
  }
  throw new Error(`Login de ${email} excedeu o limite de tentativas`);
}

async function autenticarMuitos(emails, senha, concorrencia) {
  return mapPool(emails, concorrencia, (email) => autenticar(email, senha));
}

function resumirAutenticacao(resultados) {
  const tempos = resultados.map((r) => r.ms);
  const tentativas = resultados.map((r) => r.tentativas);
  return {
    total: resultados.length,
    ok: resultados.filter((r) => r.token).length,
    comEsperaPorLimite: tentativas.filter((t) => t > 1).length,
    tempoMs: resumirTempos(tempos),
  };
}

async function criarSalaAtiva(token) {
  const sala = await pedidoHttp('POST', '/api/sessions', {
    token,
    corpo: { name: 'Sala de carga T25' },
  });
  if (!sala.ok) throw new Error(`Criar sala falhou (${sala.status}): ${sala.texto}`);
  const inicio = await pedidoHttp('POST', `/api/sessions/${sala.json.code}/start`, { token });
  if (!inicio.ok) throw new Error(`Iniciar sala falhou (${inicio.status}): ${inicio.texto}`);
  return { code: sala.json.code, token };
}

// ---------- Join e hub ----------

async function entrarAlunos(code, alunos, concorrencia) {
  const tempos = [];
  const erros = {};
  let ok = 0;
  let tentativasTotais = 0;
  let conflitos409 = 0;
  await mapPool(alunos, concorrencia, async (aluno, i) => {
    // O join corre numa transação Serializable e devolve 409 quando perde um deadlock.
    // Tal como um cliente real, tenta outra vez algumas vezes.
    for (let tentativa = 0; tentativa < 8; tentativa++) {
      tentativasTotais++;
      const r = await pedidoHttp('POST', `/api/sessions/${code}/join`, {
        token: aluno.token,
        corpo: { anonymous: i % 2 === 0 },
      });
      tempos.push(r.ms);
      if (r.ok) {
        ok++;
        return;
      }
      if (r.status === 409 && tentativa < 7) {
        conflitos409++;
        await sleep(200);
        continue;
      }
      erros[r.status] = (erros[r.status] || 0) + 1;
      return;
    }
  });
  return {
    total: alunos.length,
    ok,
    tentativasTotais,
    conflitos409,
    erros,
    ms: resumirTempos(tempos),
  };
}

class ClienteHub {
  constructor(wsBase, token, nome) {
    this.nome = nome;
    this.ws = new WebSocket(`${wsBase}/hubs/rooms?access_token=${encodeURIComponent(token)}`);
    this.buffer = '';
    this.proximoId = 1;
    this.pendentes = new Map();
    this.esperaHandshake = null;
    this.aoEvento = null;
    this.fechoSignalR = false;
    this.ping = null;
  }

  get ligado() {
    return this.ws.readyState === WebSocket.OPEN && !this.fechoSignalR;
  }

  async conectar(timeoutMs = 30000) {
    await new Promise((resolve, reject) => {
      const timer = setTimeout(() => reject(new Error('Timeout ao abrir WebSocket')), timeoutMs);
      this.ws.onopen = () => {
        clearTimeout(timer);
        resolve();
      };
      this.ws.onerror = () => {
        clearTimeout(timer);
        reject(new Error('Erro no WebSocket'));
      };
      this.ws.onclose = () => {
        clearTimeout(timer);
        reject(new Error('WebSocket fechado'));
      };
    });

    const handshake = new Promise((resolve, reject) => {
      const timer = setTimeout(() => reject(new Error('Timeout no handshake SignalR')), timeoutMs);
      this.esperaHandshake = {
        resolve: () => {
          clearTimeout(timer);
          resolve();
        },
        reject: (erro) => {
          clearTimeout(timer);
          reject(erro);
        },
      };
    });

    this.ws.onmessage = (evento) => this.receber(String(evento.data));
    this.ws.onclose = () => {
      clearInterval(this.ping);
      const erro = new Error('WebSocket fechado');
      this.esperaHandshake?.reject(erro);
      for (const pendente of this.pendentes.values()) pendente.reject(erro);
      this.pendentes.clear();
    };
    this.enviar({ protocol: 'json', version: 1 });
    await handshake;
    // Mantém a ligação ativa durante o join e as fases de escrita.
    this.ping = setInterval(() => {
      if (this.ligado) this.enviar({ type: 6 });
    }, 15000);
  }

  enviar(mensagem) {
    this.ws.send(JSON.stringify(mensagem) + '\x1e');
  }

  async invocar(alvo, argumentos, timeoutMs = 30000) {
    if (!this.ligado) throw new Error('WebSocket fechado');
    const id = String(this.proximoId++);
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        this.pendentes.delete(id);
        reject(new Error(`Timeout em ${alvo}`));
      }, timeoutMs);
      this.pendentes.set(id, {
        resolve: (valor) => {
          clearTimeout(timer);
          resolve(valor);
        },
        reject: (erro) => {
          clearTimeout(timer);
          reject(erro);
        },
      });
      this.enviar({ type: 1, invocationId: id, target: alvo, arguments: argumentos });
    });
  }

  receber(mensagem) {
    this.buffer += mensagem;
    let separador;
    while ((separador = this.buffer.indexOf('\x1e')) >= 0) {
      const bruto = this.buffer.slice(0, separador);
      this.buffer = this.buffer.slice(separador + 1);
      if (!bruto) continue;
      let mensagemJson;
      try {
        mensagemJson = JSON.parse(bruto);
      } catch {
        continue;
      }
      this.tratar(mensagemJson);
    }
  }

  tratar(mensagem) {
    if (this.esperaHandshake && mensagem.type === undefined) {
      if (mensagem.error) this.esperaHandshake.reject(new Error(mensagem.error));
      else this.esperaHandshake.resolve();
      this.esperaHandshake = null;
      return;
    }
    if (mensagem.type === 3) {
      const pendente = this.pendentes.get(mensagem.invocationId);
      if (!pendente) return;
      this.pendentes.delete(mensagem.invocationId);
      if (mensagem.error) pendente.reject(new Error(mensagem.error));
      else pendente.resolve(mensagem.result);
      return;
    }
    if (mensagem.type === 1 && this.aoEvento) {
      this.aoEvento(mensagem.target, mensagem.arguments?.[0], performance.now());
    }
    if (mensagem.type === 7) {
      this.fechoSignalR = true;
      this.fechar();
    }
  }

  fechar() {
    clearInterval(this.ping);
    try {
      this.ws.close();
    } catch {
      // já fechado
    }
  }
}

async function ligarClientes(wsBase, code, contas, concorrencia) {
  const resultados = await mapPool(contas, concorrencia, async (conta) => {
    const inicio = performance.now();
    const cliente = new ClienteHub(wsBase, conta.token, conta.nome);
    try {
      await cliente.conectar();
      const antesJoin = performance.now();
      await cliente.invocar('JoinRoom', [code]);
      return {
        ok: true,
        cliente,
        ms: performance.now() - inicio,
        msJoinRoom: performance.now() - antesJoin,
      };
    } catch (erro) {
      cliente.fechar();
      return { ok: false, erro: erro.message, ms: performance.now() - inicio };
    }
  });

  const ligados = resultados.filter((r) => r.ok).map((r) => r.cliente);
  const erros = {};
  for (const r of resultados.filter((r) => !r.ok)) {
    erros[r.erro] = (erros[r.erro] || 0) + 1;
  }
  return {
    clientes: ligados,
    resumo: {
      tentados: contas.length,
      ligados: ligados.length,
      alunosLigados: ligados.filter((c) => c.nome.startsWith('aluno-')).length,
      erros,
      ms: resumirTempos(resultados.map((r) => r.ms)),
      msJoinRoom: resumirTempos(
        resultados.filter((r) => r.ok).map((r) => r.msJoinRoom),
      ),
    },
  };
}

// ---------- RNF01: eventos SignalR após escritas REST ----------

function ligarRegistoEventos({ ligados, total }, votosEsperados, chaveEvento) {
  const escritas = new Map();

  for (const cliente of ligados) {
    cliente.aoEvento = (alvo, payload, agora) => {
      if (alvo !== 'QuestionChanged' || payload?.votes !== votosEsperados) return;
      const escrita = escritas.get(chaveEvento(payload));
      if (escrita && !escrita.entregas.has(cliente)) {
        escrita.entregas.set(cliente, agora - escrita.inicio);
      }
    };
  }

  return {
    registar(chave) {
      escritas.set(chave, { inicio: performance.now(), entregas: new Map() });
    },
    apagar(chave) {
      escritas.delete(chave);
    },
    async resumir(timeoutMs = 20000) {
      // Os pedidos REST já terminaram. Só restam as escritas bem-sucedidas.
      const confirmadas = [...escritas.values()];
      const ativos = ligados.filter((c) => c.ligado);
      const limite = performance.now() + timeoutMs;
      while (performance.now() < limite &&
        confirmadas.some(({ entregas }) => ativos.some((c) => c.ligado && !entregas.has(c)))) {
        await sleep(50);
      }

      for (const cliente of ligados) cliente.aoEvento = null;
      const latencias = confirmadas.flatMap(({ entregas }) => [...entregas.values()]);
      const totalEsperado = confirmadas.length * total;
      const contagens = ligados.map((c) => confirmadas.filter(({ entregas }) => entregas.has(c)).length);
      return {
        esperadosPorCliente: confirmadas.length,
        recebidosTodos: totalEsperado > 0 && latencias.length === totalEsperado,
        minimoPorCliente: ligados.length === total ? Math.min(...contagens) : 0,
        totalEsperado,
        totalEntregas: latencias.length,
        entregasEmFalta: totalEsperado - latencias.length,
        foraDoLimiar: latencias.filter((ms) => ms > OBJETIVOS.rnf01Ms).length,
        latenciaMs: resumirTempos(latencias),
      };
    },
  };
}

async function criarPerguntas(code, alunos, clientes, opts) {
  // A dúvida nasce com o voto do autor.
  const registo = ligarRegistoEventos(clientes, 1, (payload) => payload.text);
  const tempos = [];
  const erros = {};
  const ids = new Array(alunos.length).fill(null);
  const marca = Date.now().toString(36);
  let ok = 0;

  await mapPool(alunos, opts.concorrencia, async (aluno, i) => {
    const texto = `Pergunta de carga ${marca} #${i}`;
    registo.registar(texto);
    const r = await pedidoHttp('POST', `/api/sessions/${code}/questions`, {
      token: aluno.token,
      corpo: { text: texto },
    });
    tempos.push(r.ms);
    if (r.ok && r.json?.id) {
      ok++;
      ids[i] = r.json.id;
    } else {
      registo.apagar(texto);
      erros[r.status] = (erros[r.status] || 0) + 1;
    }
  });

  return {
    ids,
    resumo: {
      total: alunos.length,
      ok,
      erros,
      ms: resumirTempos(tempos),
      eventos: await registo.resumir(),
    },
  };
}

async function votar(code, alunos, ids, clientes, opts) {
  // Só um aluno vota em cada dúvida, que passa de um para dois votos.
  const registo = ligarRegistoEventos(clientes, 2, (payload) => payload.id);
  const tempos = [];
  const erros = {};
  let ok = 0;

  await mapPool(alunos, opts.concorrencia, async (aluno, i) => {
    const alvo = ids.length > 1 ? ids[(i + 1) % ids.length] : null;
    if (!alvo) {
      erros['sem-pergunta-de-outro-aluno'] = (erros['sem-pergunta-de-outro-aluno'] || 0) + 1;
      return;
    }
    registo.registar(alvo);
    const r = await pedidoHttp('POST', `/api/questions/${alvo}/votes`, { token: aluno.token });
    tempos.push(r.ms);
    if (r.ok && r.json?.votes === 2) ok++;
    else {
      registo.apagar(alvo);
      erros[r.status] = (erros[r.status] || 0) + 1;
    }
  });

  return {
    total: alunos.length,
    ok,
    erros,
    ms: resumirTempos(tempos),
    eventos: await registo.resumir(),
  };
}

// ---------- Relatório ----------

async function guardarRelatorio(dados, caminho) {
  await mkdir(dirname(caminho), { recursive: true });
  await writeFile(caminho, JSON.stringify(dados, null, 2) + '\n', 'utf8');
}

function imprimirResumo(r) {
  for (const [nome, fase] of Object.entries({ Perguntas: r.resultados.perguntas, Votos: r.resultados.votos })) {
    console.log(`${nome}: ${fase.ok}/${fase.total} escritas, ` +
      `${fase.eventos.totalEntregas}/${fase.eventos.totalEsperado} entregas únicas.`);
  }

  const { RNF01, RNF07, RNF08 } = r.objetivos;
  const formatarMs = (ms) => ms === null ? 'sem medição' : `${ms} ms`;
  console.log('\n=== Objetivos ===');
  console.log(`RNF01: ${RNF01.cumprido ? 'CUMPRIDO' : 'NÃO CUMPRIDO'} no cenário — máx. ${formatarMs(RNF01.valorMs)}`);
  console.log(`RNF07: ${RNF07.alunosSimultaneos}/${RNF07.minimo} alunos simulados em simultâneo — validação parcial`);
  console.log(`RNF08: ${formatarMs(RNF08.estimado4gMs)} estimados para 4G — validação em browser pendente`);
  console.log(`Duração total: ${(r.duracaoTotalMs / 1000).toFixed(1)} s`);
}

try {
  await executar();
} catch (erro) {
  console.error(`\nERRO: ${erro.message}`);
  process.exit(1);
}

