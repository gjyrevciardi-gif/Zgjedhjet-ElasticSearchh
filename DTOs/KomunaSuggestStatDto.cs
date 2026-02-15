namespace APIzgjedhjet.DTOs
{
    /// <summary>
    /// Response model for the "top suggested komunas" endpoint.
    /// Data is sourced exclusively from Redis.
    /// </summary>
    public class KomunaSuggestStatDto
    {
        public string Komuna { get; set; } = string.Empty;
        public long NrISugjerimeve { get; set; }
    }
}
