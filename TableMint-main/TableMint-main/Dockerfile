FROM node:22-alpine AS web
WORKDIR /src
COPY tablemint-web/package.json tablemint-web/package-lock.json* tablemint-web/
WORKDIR /src/tablemint-web
# esbuild 寫完二進位檔後立刻執行，在 Docker Desktop 上會遇到 ETXTBSY，重試一次即可。
RUN npm install || (sleep 2 && npm install)
COPY tablemint-web/ ./
WORKDIR /src
RUN mkdir -p TableMint.WebApi/wwwroot
WORKDIR /src/tablemint-web
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY TableMint.slnx ./
COPY TableMint.Domain/TableMint.Domain.csproj TableMint.Domain/
COPY TableMint.Application/TableMint.Application.csproj TableMint.Application/
COPY TableMint.Infrastructure/TableMint.Infrastructure.csproj TableMint.Infrastructure/
COPY TableMint.WebApi/TableMint.WebApi.csproj TableMint.WebApi/
RUN dotnet restore TableMint.WebApi/TableMint.WebApi.csproj

COPY TableMint.Domain/ TableMint.Domain/
COPY TableMint.Application/ TableMint.Application/
COPY TableMint.Infrastructure/ TableMint.Infrastructure/
COPY TableMint.WebApi/ TableMint.WebApi/
COPY --from=web /src/TableMint.WebApi/wwwroot TableMint.WebApi/wwwroot
RUN dotnet publish TableMint.WebApi/TableMint.WebApi.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish ./
EXPOSE 8080
ENTRYPOINT ["dotnet", "TableMint.WebApi.dll"]
