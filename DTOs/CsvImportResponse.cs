namespace APIzgjedhjet.DTOs
{
    public class CsvImportResponse
    {
        public bool Success { get; set; }
        public string Message { get; set; } = "";
        public int RecordsImported { get; set; }
        public List<string> Errors { get; set; } = new();
    }
}
