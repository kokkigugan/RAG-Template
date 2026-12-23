namespace Rag.VectorStores.Qdrant;

public sealed class QdrantOptions
{
    public const string SectionName = "Qdrant";

    public string Host { get; set; } = "localhost";
    public int GrpcPort { get; set; } = 6334;
    public bool Https { get; set; }
    public string? ApiKey { get; set; }
    public string CollectionName { get; set; } = "rag_chunks";
    public int VectorDimensions { get; set; } = 768;
}
