using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Tessra.Api.Data;

/// <summary>Lets <c>dotnet ef</c> build the model without running the app's startup and configuration checks.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<TessraDbContext>
{
    public TessraDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<TessraDbContext>().UseSqlite("Data Source=design-time.db").Options);
}
