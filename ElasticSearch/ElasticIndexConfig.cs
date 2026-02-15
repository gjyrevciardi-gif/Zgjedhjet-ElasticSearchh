using Nest;

namespace APIzgjedhjet.ElasticSearch
{
    /// <summary>
    /// Holds the Elasticsearch index name constant and provides a helper
    /// that builds the CreateIndexDescriptor with the custom "komuna_analyzer"
    /// (standard tokenizer + lowercase + asciifolding filters).
    /// </summary>
    public static class ElasticIndexConfig
    {
        public const string IndexName = "zgjedhjet";

        /// <summary>
        /// Creates (or re-creates) the Elasticsearch index with:
        ///   - custom analyzer "komuna_analyzer" for case/accent-insensitive search
        ///   - explicit mapping: "komuna" field stored as BOTH keyword and text
        /// </summary>
        public static CreateIndexResponse EnsureIndex(IElasticClient client)
        {
            // Delete existing index so a fresh migration starts clean.
            if (client.Indices.Exists(IndexName).Exists)
                client.Indices.Delete(IndexName);

            return client.Indices.Create(IndexName, c => c
                .Settings(s => s
                    .Analysis(a => a
                        .Analyzers(an => an
                            .Custom("komuna_analyzer", ca => ca
                                .Tokenizer("standard")
                                .Filters("lowercase", "asciifolding")
                            )
                        )
                    )
                )
                .Map<ZgjedhjetDocument>(m => m
                    .Properties(p => p
                        .Number(n => n.Name(f => f.Id).Type(NumberType.Integer))
                        .Keyword(k => k.Name(f => f.Kategoria))
                        // "komuna": keyword sub-field for grouping + text for search
                        .Text(t => t
                            .Name(f => f.Komuna)
                            .Analyzer("komuna_analyzer")
                            .Fields(ff => ff
                                .Keyword(kk => kk.Name("keyword"))
                            )
                        )
                        .Keyword(k => k.Name(f => f.Qendra_e_Votimit))
                        .Keyword(k => k.Name(f => f.VendVotimi))
                        .Keyword(k => k.Name(f => f.Partia))
                        .Number(n => n.Name(f => f.NrVotave).Type(NumberType.Integer))
                    )
                )
            );
        }
    }
}
