FROM node:24-slim AS build
WORKDIR /src
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
# Vazio = sem login com Google. O Google não aceita o IP da rede como origem, só o localhost.
ARG VITE_GOOGLE_CLIENT_ID
RUN npm run build-only

FROM caddy:2-alpine
COPY Caddyfile /etc/caddy/Caddyfile
COPY --from=build /src/dist /srv
