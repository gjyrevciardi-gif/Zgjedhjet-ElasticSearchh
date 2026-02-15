using Microsoft.EntityFrameworkCore;
using APIzgjedhjet.Entities;

namespace APIzgjedhjet.Data
{
    public class LifeDbContext : DbContext
    {
        public LifeDbContext(DbContextOptions<LifeDbContext> options) : base(options) { }
        public DbSet<Zgjedhjet> Zgjedhjet { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            
            modelBuilder.Entity<Zgjedhjet>().Property(e => e.Komuna).HasConversion<string>();
            modelBuilder.Entity<Zgjedhjet>().Property(e => e.Kategoria).HasConversion<string>();
            modelBuilder.Entity<Zgjedhjet>().Property(e => e.Partia).HasConversion<string>();
        }
    }
}