using Nest;

namespace APIzgjedhjet.ElasticSearch
{
    /// <summary>
    /// Elasticsearch document model that mirrors the SQL Zgjedhjet entity.
    /// The "komuna" field is mapped as both keyword (for filtering/grouping/returning
    /// the original value) and text with a custom analyzer (for case/accent-insensitive
    /// prefix search and suggestion).
    /// </summary>
    [ElasticsearchType(RelationName = "zgjedhjet")]
    public class ZgjedhjetDocument
    {
        [Keyword]
        public int Id { get; set; }

        [Keyword]
        public string Kategoria { get; set; } = string.Empty;

        // Stored as keyword for filtering & grouping; sub-field "search" used for suggest.
        [Text(Name = "komuna", Analyzer = "komuna_analyzer")]
        [PropertyName("komuna")]
        public string Komuna { get; set; } = string.Empty;

        [Keyword]
        public string Qendra_e_Votimit { get; set; } = string.Empty;

        [Keyword]
        public string VendVotimi { get; set; } = string.Empty;

        [Keyword]
        public string Partia { get; set; } = string.Empty;

        [Number(NumberType.Integer)]
        public int NrVotave { get; set; }
    }
}
