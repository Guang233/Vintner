using Microsoft.EntityFrameworkCore;

namespace Vintner.Infrastructure.Persistence;

/// <summary>
/// Main SQLite database (docs/03-data-model.md). Entities are added starting with M1.
/// </summary>
public sealed class VintnerDbContext(DbContextOptions<VintnerDbContext> options) : DbContext(options);
