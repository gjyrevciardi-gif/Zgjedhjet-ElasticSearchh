using APIzgjedhjet.Enums;

namespace APIzgjedhjet.Entities
{
    public class Zgjedhjet
    {
        public int Id { get; set; }
        public Kategoria Kategoria { get; set; }
        public Komuna Komuna { get; set; }
        public string Qendra_e_Votimit { get; set; } = string.Empty;
        public string VendVotimi { get; set; } = string.Empty;
        public Partia Partia { get; set; }
        public int NrVotave { get; set; }
    }
}