namespace Rag.VectorStores.PgVector;

public sealed class PgVectorOptions
{
    public const string SectionName = "PgVector";

    public string ConnectionString { get; set; } = string.Empty;
    public string TableName { get; set; } = "rag_chunks";
    public int VectorDimensions { get; set; } = 768;
}
