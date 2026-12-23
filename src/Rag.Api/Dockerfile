FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Rag.Core/Rag.Core.csproj src/Rag.Core/
COPY src/Rag.Providers.Ollama/Rag.Providers.Ollama.csproj src/Rag.Providers.Ollama/
COPY src/Rag.Providers.OpenAI/Rag.Providers.OpenAI.csproj src/Rag.Providers.OpenAI/
COPY src/Rag.VectorStores.InMemory/Rag.VectorStores.InMemory.csproj src/Rag.VectorStores.InMemory/
COPY src/Rag.VectorStores.Qdrant/Rag.VectorStores.Qdrant.csproj src/Rag.VectorStores.Qdrant/
COPY src/Rag.VectorStores.PgVector/Rag.VectorStores.PgVector.csproj src/Rag.VectorStores.PgVector/
COPY src/Rag.Api/Rag.Api.csproj src/Rag.Api/

RUN dotnet restore src/Rag.Api/Rag.Api.csproj

COPY src/ src/
RUN dotnet publish src/Rag.Api/Rag.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Rag.Api.dll"]
