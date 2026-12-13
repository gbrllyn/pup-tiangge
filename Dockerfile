FROM node:24-bookworm-slim AS assets
WORKDIR /src
COPY package.json package-lock.json ./
RUN npm ci --ignore-scripts
COPY wwwroot ./wwwroot
RUN npm run build:assets

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY Tiangge.csproj ./
RUN dotnet restore Tiangge.csproj
COPY . ./
COPY --from=assets /src/wwwroot/dist ./wwwroot/dist
RUN dotnet publish Tiangge.csproj -c Release --no-restore -o /publish

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /publish ./
ENV ASPNETCORE_HTTP_PORTS=10000
EXPOSE 10000
USER $APP_UID
ENTRYPOINT ["dotnet", "Tiangge.dll"]
