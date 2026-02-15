using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nest;
using StackExchange.Redis;
using APIzgjedhjet.Data;
using APIzgjedhjet.ElasticSearch;
using APIzgjedhjet.DTOs;
using APIzgjedhjet.Enums;

namespace APIzgjedhjet.Controllers
{
    /// <summary>
    /// Dedicated controller for Elasticsearch and Redis functionality.
    /// 
    /// Endpoints:
    ///   POST  /api/ZgjedhjetElasticSearch/import   – Migrate SQL → Elasticsearch
    ///   GET   /api/ZgjedhjetElasticSearch           – Read/filter/aggregate from ES
    ///   GET   /api/ZgjedhjetElasticSearch/suggest   – Suggest komunas (ES) + record stats (Redis)
    ///   GET   /api/ZgjedhjetElasticSearch/stats     – Top suggested komunas (Redis only)
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    public class ZgjedhjetElasticSearchController : ControllerBase
    {
        private readonly LifeDbContext _context;
        private readonly IElasticClient _elasticClient;
        private readonly IConnectionMultiplexer _redis;

        // Redis sorted-set key that stores suggestion counts for each komuna.
        private const string RedisSuggestKey = "komuna:suggest:counts";

        public ZgjedhjetElasticSearchController(
            LifeDbContext context,
            IElasticClient elasticClient,
            IConnectionMultiplexer redis)
        {
            _context = context;
            _elasticClient = elasticClient;
            _redis = redis;
        }

        // ─────────────────────────────────────────────────────────────────────────
        // POST /api/ZgjedhjetElasticSearch/import
        // Reads all records from SQL, transforms them and indexes them in ES.
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Migrates all Zgjedhjet records from SQL Server to Elasticsearch.
        /// Only used for data migration – does NOT read CSV or write to SQL.
        /// </summary>
        [HttpPost("import")]
        public async Task<IActionResult> ImportToElastic()
        {
            try
            {
                // 1. Ensure the index exists with correct mappings and analyzers.
                var createResponse = ElasticIndexConfig.EnsureIndex(_elasticClient);
                if (!createResponse.IsValid)
                    return StatusCode(500, new { success = false, message = "Failed to create ES index.", error = createResponse.DebugInformation });

                // 2. Read all records from SQL.
                var records = await _context.Zgjedhjet.AsNoTracking().ToListAsync();
                if (records.Count == 0)
                    return Ok(new { success = true, message = "No records found in SQL database.", indexed = 0 });

                // 3. Transform SQL entities to ES documents.
                var documents = records.Select(r => new ZgjedhjetDocument
                {
                    Id = r.Id,
                    Kategoria = r.Kategoria.ToString(),
                    // Replace underscores back to spaces for human-readable komunas.
                    Komuna = r.Komuna.ToString().Replace("_", " "),
                    Qendra_e_Votimit = r.Qendra_e_Votimit,
                    VendVotimi = r.VendVotimi,
                    Partia = r.Partia.ToString(),
                    NrVotave = r.NrVotave
                }).ToList();

                // 4. Bulk-index in ES (chunked at 1 000 per batch for performance).
                int totalIndexed = 0;
                const int batchSize = 1000;

                for (int i = 0; i < documents.Count; i += batchSize)
                {
                    var batch = documents.Skip(i).Take(batchSize).ToList();
                    var bulkResponse = await _elasticClient.BulkAsync(b => b
                        .Index(ElasticIndexConfig.IndexName)
                        .IndexMany(batch)
                    );

                    if (bulkResponse.Errors)
    return StatusCode(500, new
    {
        success = false,
        message = "Bulk index failed.",
        error = bulkResponse.DebugInformation
    });

                    totalIndexed += batch.Count;
                }

                // 5. Refresh the index so records are immediately searchable.
                await _elasticClient.Indices.RefreshAsync(ElasticIndexConfig.IndexName);

                return Ok(new
                {
                    success = true,
                    message = $"Successfully indexed {totalIndexed} records into Elasticsearch.",
                    indexed = totalIndexed
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { success = false, message = ex.Message });
            }
        }

        // ─────────────────────────────────────────────────────────────────────────
        // GET /api/ZgjedhjetElasticSearch
        // Identical behaviour to Assignment 1 – point 4, but reads from ES.
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Reads, filters and aggregates election data directly from Elasticsearch.
        /// Parameters, filtering logic, aggregation logic, response model and returned
        /// results are 100 % identical to Assignment 1 – point 4.
        /// 
        /// All parameters are optional (nullable) and received via [FromForm].
        /// - All null  → return all records (grouped by party)
        /// - Some set  → apply the corresponding filters
        /// 
        /// qendra_e_votimit / vendVotimi: validated for existence; 404 if not found.
        /// partia (other than TeGjitha): returns total votes for that single party.
        /// Otherwise: returns total votes grouped by party, ordered by party name.
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> Get(
            [FromQuery] Kategoria? kategoria,
            [FromQuery] Komuna? komuna,
            [FromQuery] string? qendra_e_votimit,
            [FromQuery] string? vendVotimi,
            [FromQuery] Partia? partia)
        {
            try
            {
                // ── Validate qendra_e_votimit existence ───────────────────────────
                if (!string.IsNullOrEmpty(qendra_e_votimit))
                {
                    var existsResponse = await _elasticClient.CountAsync<ZgjedhjetDocument>(c => c
                        .Index(ElasticIndexConfig.IndexName)
                        .Query(q => q
                            .Term(t => t.Field(f => f.Qendra_e_Votimit).Value(qendra_e_votimit))
                        )
                    );

                    if (!existsResponse.IsValid || existsResponse.Count == 0)
                        return NotFound(new { message = "Qendra e votimit nuk ekziston" });
                }

                // ── Validate vendVotimi existence ─────────────────────────────────
                if (!string.IsNullOrEmpty(vendVotimi))
                {
                    var existsResponse = await _elasticClient.CountAsync<ZgjedhjetDocument>(c => c
                        .Index(ElasticIndexConfig.IndexName)
                        .Query(q => q
                            .Term(t => t.Field(f => f.VendVotimi).Value(vendVotimi))
                        )
                    );

                    if (!existsResponse.IsValid || existsResponse.Count == 0)
                        return NotFound(new { message = "Vendvotimi nuk ekziston" });
                }

                // ── Build bool query filters ──────────────────────────────────────
                var mustFilters = new List<Func<QueryContainerDescriptor<ZgjedhjetDocument>, QueryContainer>>();

                if (kategoria.HasValue && kategoria != Kategoria.TeGjitha)
                {
                    var katStr = kategoria.Value.ToString();
                    mustFilters.Add(q => q.Term(t => t.Field(f => f.Kategoria).Value(katStr)));
                }

                if (komuna.HasValue && komuna != Komuna.TeGjitha)
                {
                    // Stored with spaces in ES (underscores replaced during import).
                    var komunaStr = komuna.Value.ToString().Replace("_", " ");
                    mustFilters.Add(q => q.Term(t => t.Field("komuna.keyword").Value(komunaStr)));
                }

                if (!string.IsNullOrEmpty(qendra_e_votimit))
                    mustFilters.Add(q => q.Term(t => t.Field(f => f.Qendra_e_Votimit).Value(qendra_e_votimit)));

                if (!string.IsNullOrEmpty(vendVotimi))
                    mustFilters.Add(q => q.Term(t => t.Field(f => f.VendVotimi).Value(vendVotimi)));

                // ── Branch: single party requested ────────────────────────────────
                if (partia.HasValue && partia != Partia.TeGjitha)
                {
                    var partiaStr = partia.Value.ToString();
                    mustFilters.Add(q => q.Term(t => t.Field(f => f.Partia).Value(partiaStr)));

                    // Sum NrVotave for the matched documents.
                    var singlePartyResponse = await _elasticClient.SearchAsync<ZgjedhjetDocument>(s => s
                        .Index(ElasticIndexConfig.IndexName)
                        .Size(0)          // we only need aggregation result
                        .Query(q => BuildBoolQuery(q, mustFilters))
                        .Aggregations(a => a
                            .Sum("total_vota", sa => sa.Field(f => f.NrVotave))
                        )
                    );

                    if (!singlePartyResponse.IsValid)
                        return StatusCode(500, new { message = singlePartyResponse.DebugInformation });

                    var total = (long)(singlePartyResponse.Aggregations.Sum("total_vota").Value ?? 0);
                    return Ok(new
                    {
                        results = new[]
                        {
                            new { partia = partiaStr, totalVota = total }
                        }
                    });
                }

                // ── Branch: all parties (grouped by partia) ───────────────────────
                // Use a terms aggregation on partia (keyword) + nested sum of NrVotave.
                var response = await _elasticClient.SearchAsync<ZgjedhjetDocument>(s => s
                    .Index(ElasticIndexConfig.IndexName)
                    .Size(0)
                    .Query(q => BuildBoolQuery(q, mustFilters))
                    .Aggregations(a => a
                        .Terms("by_partia", t => t
                            .Field(f => f.Partia)
                            .Size(200)          // enough to cover all party enum values
                            .Order(o => o.KeyAscending())
                            .Aggregations(aa => aa
                                .Sum("total_vota", sa => sa.Field(f => f.NrVotave))
                            )
                        )
                    )
                );

                if (!response.IsValid)
                    return StatusCode(500, new { message = response.DebugInformation });

                var byPartia = response.Aggregations.Terms("by_partia");
                var results = byPartia.Buckets.Select(b => new
                {
                    partia = b.Key,
                    totalVota = (long)(b.Sum("total_vota").Value ?? 0)
                })
                .OrderBy(x => x.partia)
                .ToList();

                return Ok(new { results });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { success = false, message = ex.Message });
            }
        }

        // ─────────────────────────────────────────────────────────────────────────
        // GET /api/ZgjedhjetElasticSearch/suggest?query=pri
        // Suggest komunas from ES; record per-komuna suggestion counts in Redis.
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Suggests komunas that match the given prefix text.
        /// - case-insensitive  (handled by "komuna_analyzer" in ES)
        /// - accent-insensitive (asciifolding filter in the same analyzer)
        /// - prefix matching   (match_phrase_prefix on the text field)
        /// - fuzzy fallback    (match with fuzziness="AUTO" for typo tolerance)
        /// 
        /// Each komuna that appears in the results has its suggestion count
        /// incremented in Redis (sorted set) – atomically and without extra reads.
        /// 
        /// Returns: ["Prishtinë", "Prizren"] or [] if no match.
        /// </summary>
        [HttpGet("suggest")]
        public async Task<IActionResult> Suggest([FromQuery] string? query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return Ok(Array.Empty<string>());

            try
            {
                // Primary: match_phrase_prefix (prefix matching)
                var prefixResponse = await _elasticClient.SearchAsync<ZgjedhjetDocument>(s => s
                    .Index(ElasticIndexConfig.IndexName)
                    .Size(0)
                    .Query(q => q
                        .MatchPhrasePrefix(m => m
                            .Field(f => f.Komuna)
                            .Query(query)
                            .MaxExpansions(50)
                        )
                    )
                    .Aggregations(a => a
                        .Terms("komunat", t => t
                            .Field("komuna.keyword")
                            .Size(50)
                        )
                    )
                );

                var komunatFound = new List<string>();

                if (prefixResponse.IsValid)
                {
                    var buckets = prefixResponse.Aggregations.Terms("komunat")?.Buckets;
                    if (buckets != null)
                        komunatFound.AddRange(buckets.Select(b => b.Key));
                }

                // Fuzzy fallback: if prefix returned nothing, try fuzzy match
                if (komunatFound.Count == 0)
                {
                    var fuzzyResponse = await _elasticClient.SearchAsync<ZgjedhjetDocument>(s => s
                        .Index(ElasticIndexConfig.IndexName)
                        .Size(0)
                        .Query(q => q
                            .Match(m => m
                                .Field(f => f.Komuna)
                                .Query(query)
                                .Fuzziness(Fuzziness.Auto)
                            )
                        )
                        .Aggregations(a => a
                            .Terms("komunat", t => t
                                .Field("komuna.keyword")
                                .Size(50)
                            )
                        )
                    );

                    if (fuzzyResponse.IsValid)
                    {
                        var buckets = fuzzyResponse.Aggregations.Terms("komunat")?.Buckets;
                        if (buckets != null)
                            komunatFound.AddRange(buckets.Select(b => b.Key));
                    }
                }

                // Deduplicate and sort.
                komunatFound = komunatFound.Distinct().OrderBy(k => k).ToList();

                // Record statistics in Redis (sorted set, no extra reads).
                if (komunatFound.Count > 0)
                {
                    var db = _redis.GetDatabase();
                    // Increment each komuna's score in the sorted set atomically.
                    var tasks = komunatFound.Select(k =>
                        db.SortedSetIncrementAsync(RedisSuggestKey, k, 1)
                    );
                    await Task.WhenAll(tasks);
                }

                return Ok(komunatFound);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { success = false, message = ex.Message });
            }
        }

        // ─────────────────────────────────────────────────────────────────────────
        // GET /api/ZgjedhjetElasticSearch/stats?top=10
        // Returns top-N most suggested komunas; data read exclusively from Redis.
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Returns the most frequently suggested komunas with their suggestion counts.
        /// Data is sourced exclusively from Redis.
        /// 
        /// Query param: top (optional, default = all)
        /// Response: [{ "komuna": "Prishtinë", "nrISugjerimeve": 125 }, ...]
        /// </summary>
        [HttpGet("stats")]
        public async Task<IActionResult> Stats([FromQuery] int? top)
        {
            try
            {
                var db = _redis.GetDatabase();

                // Read the sorted set in descending score order.
                // If 'top' is specified, take only that many entries.
                long start = 0;
                long stop = top.HasValue && top.Value > 0 ? top.Value - 1 : -1; // -1 = all

                var entries = await db.SortedSetRangeByRankWithScoresAsync(
                    RedisSuggestKey,
                    start,
                    stop,
                    Order.Descending
                );

                var result = entries.Select(e => new KomunaSuggestStatDto
                {
                    Komuna = e.Element!,
                    NrISugjerimeve = (long)e.Score
                }).ToList();

                return Ok(result);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { success = false, message = ex.Message });
            }
        }

        // ─────────────────────────────────────────────────────────────────────────
        // Private helpers
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Builds a bool/must query from a list of filter descriptors,
        /// or a match_all query when no filters are present.
        /// </summary>
        private static QueryContainer BuildBoolQuery(
            QueryContainerDescriptor<ZgjedhjetDocument> q,
            List<Func<QueryContainerDescriptor<ZgjedhjetDocument>, QueryContainer>> filters)
        {
            if (filters.Count == 0)
                return q.MatchAll();

            return q.Bool(b => b.Must(filters.ToArray()));
        }
    }
}
