using Microsoft.EntityFrameworkCore;

namespace SaaSPlatform.Infrastructure.Data;

// The single EF Core context for the whole app. It is empty for now.
// Step 3 adds the tenant query filters here, which is the core of this project.
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options);
