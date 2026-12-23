FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Rag.Core/Rag.Core.csproj src/Rag.Core/
COPY src/Rag.Web/Rag.Web.csproj src/Rag.Web/

RUN dotnet restore src/Rag.Web/Rag.Web.csproj

COPY src/Rag.Core/ src/Rag.Core/
COPY src/Rag.Web/ src/Rag.Web/
RUN dotnet publish src/Rag.Web/Rag.Web.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Rag.Web.dll"]
