FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY dotnet-tools.json ./
COPY Hermes.Api/Hermes.Api.csproj Hermes.Api/
RUN dotnet tool restore && dotnet restore Hermes.Api/Hermes.Api.csproj
COPY Hermes.Api/ Hermes.Api/
RUN dotnet publish Hermes.Api/Hermes.Api.csproj -c Release -o /app --no-restore
# O "ef" arranca o Program.cs, que exige estes valores. São falsos, só valem neste comando e não ligam a nada.
RUN ASPNETCORE_ENVIRONMENT=Development \
    Email__Provider=Console \
    ConnectionStrings__Default="Server=build" \
    Jwt__Key=chave-falsa-so-para-o-build-0000000000 \
    Otp__HmacKey=outra-chave-falsa-so-para-o-build-00000 \
    dotnet ef migrations bundle --project Hermes.Api --configuration Release -o /app/efbundle

# A mesma imagem serve a API e o passo das migrações (./efbundle).
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Hermes.Api.dll"]
