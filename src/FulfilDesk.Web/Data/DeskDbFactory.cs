using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FulfilDesk.Web.Data;

public sealed class DeskDbFactory : IDesignTimeDbContextFactory<DeskDb>
{
    public DeskDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<DeskDb>()
        .UseSqlite("Data Source=:memory:").Options);
}
