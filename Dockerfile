# Imagem única: PostgreSQL 17 + API .NET 10 (que também serve o front React).
#   docker compose up -d --build   →   http://localhost:8080

# ---------------------------------------------------------------- 1) front
FROM node:24-alpine AS web
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci
COPY web/ ./
RUN npm run build

# ---------------------------------------------------------------- 2) API (musl, igual à imagem final)
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS api
WORKDIR /src
COPY src/ControleFinanceiro.Api/ControleFinanceiro.Api.csproj ./
RUN dotnet restore -r linux-musl-x64
COPY src/ControleFinanceiro.Api/ ./
RUN dotnet publish -c Release -r linux-musl-x64 --self-contained false --no-restore -o /out

# ---------------------------------------------------------------- 3) runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS dotnet

# Base Alpine de propósito: o volume de dados existente foi criado pelo postgres:17-alpine
# (trocar para Debian mudaria a collation do sistema e poderia invalidar índices de texto).
FROM postgres:17-alpine
RUN apk add --no-cache icu-libs icu-data-full libstdc++ libgcc tzdata \
 && addgroup -S app && adduser -S -G app -h /app app
COPY --from=dotnet /usr/share/dotnet /usr/share/dotnet
RUN ln -s /usr/share/dotnet/dotnet /usr/bin/dotnet

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    TZ=America/Sao_Paulo

WORKDIR /app
COPY --from=api /out ./
COPY --from=web /web/dist ./wwwroot
COPY docker/iniciar.sh /usr/local/bin/iniciar.sh
RUN sed -i 's/\r$//' /usr/local/bin/iniciar.sh && chmod +x /usr/local/bin/iniciar.sh && chown -R app:app /app

EXPOSE 8080 5432
HEALTHCHECK --interval=10s --timeout=3s --start-period=40s --retries=5 \
  CMD wget -qO- http://127.0.0.1:8080/health >/dev/null || exit 1

ENTRYPOINT ["/usr/local/bin/iniciar.sh"]
CMD []
