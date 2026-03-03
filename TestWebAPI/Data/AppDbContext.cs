using Microsoft.EntityFrameworkCore;
using TestWebAPI.Models;

namespace TestWebAPI.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<ValueEntry> Values => Set<ValueEntry>();
    public DbSet<ResultEntry> Results => Set<ResultEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ResultEntry>()
            .HasIndex(r => r.FileName)
            .IsUnique();
    }
}