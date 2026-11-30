using FulfilDesk.Web.Domain;
using Microsoft.Data.Sqlite;

namespace FulfilDesk.Web.Data;

public sealed record DeskSettings(Uri Source, Uri Listener, string DataPath, bool IsDemo = false, Uri? PublicOrigin = null)
{
    public Uri Origin => PublicOrigin ?? Listener;
    public DateOnly DefaultDate(TimeProvider clock) => IsDemo
        ? Demo.PortfolioDemo.WorkDate : DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
    public void RequireOperational()
    {
        if (IsDemo) throw new DeskException("This fictional portfolio demo is read-only. Connections, uploads and operational actions are disabled.");
    }
}

public static class Storage
{
    public static string Resolve(string contentRoot, string relative)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(contentRoot));
        if (root != SolutionContentRoot())
            throw new DeskException("Web content root must be this FulfilDesk solution's src/FulfilDesk.Web directory. Content-root overrides cannot authorize storage in another project or external directory.");
        var path = Path.GetFullPath(Path.Combine(root, relative));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            path.StartsWith(Path.Combine(root, "wwwroot") + Path.DirectorySeparatorChar, StringComparison.Ordinal) || path == Path.Combine(root, "wwwroot"))
            throw new DeskException("DataDirectory must be a private directory under the web content root, outside wwwroot.");
        for (var info = new DirectoryInfo(path); info != null; info = info.Parent)
            if (info.LinkTarget != null) throw new DeskException("Symlinked storage paths are not supported.");
        Directory.CreateDirectory(path);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var db = Path.Combine(path, "fulfildesk.db");
        if (new FileInfo(db).LinkTarget != null) throw new DeskException("Symlinked databases are not supported.");
        return path;
    }

    public static bool TryCreateDatabase(string path)
    {
        var database = Path.Combine(path, "fulfildesk.db");
        try
        {
            using var file = File.Open(database, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            return true;
        }
        catch (IOException) when (File.Exists(database)) { return false; }
    }

    public static async Task RequireSourceOwnership(string path, Uri source)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(path, "fulfildesk.db"), Mode = SqliteOpenMode.ReadOnly,
            Pooling = false, DefaultTimeout = 5
        };
        const string unknown = "Cannot establish the existing database's NexaCart source ownership; migrations were not applied.";
        try
        {
            await using var connection = new SqliteConnection(connectionString.ToString());
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            // Read only the stable ownership marker so preflight works on older supported schemas.
            command.CommandText = "SELECT Id, SourceUrl FROM Metadata LIMIT 2";
            await using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync() || reader.GetInt32(0) != 1 || reader.IsDBNull(1)) throw new DeskException(unknown);
            var owner = reader.GetString(1);
            if (string.IsNullOrWhiteSpace(owner) || await reader.ReadAsync()) throw new DeskException(unknown);
            if (!string.Equals(owner, source.AbsoluteUri, StringComparison.Ordinal))
                throw new DeskException("Database belongs to a different NexaCart URL. Source replacement requires an explicitly approved separate database.");
        }
        catch (SqliteException) { throw new DeskException(unknown); }
    }

    public static string CreateDemoDirectory(string contentRoot, bool useTemporaryStorage = false)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(contentRoot));
        if (root != SolutionContentRoot() && root != Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))
            throw new DeskException("Demo content root must be the owned web project or the published application directory.");
        string path;
        if (useTemporaryStorage)
            path = Directory.CreateTempSubdirectory("fulfildesk-portfolio-").FullName;
        else
        {
            var parent = Path.Combine(root, ".portfolio-demo");
            for (var info = new DirectoryInfo(parent); info != null; info = info.Parent)
                if (info.Exists && info.LinkTarget != null) throw new DeskException("Symlinked demo storage is not supported.");
            Directory.CreateDirectory(parent);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(parent, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            path = Path.Combine(parent, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        // CreateNew guarantees that bootstrap cannot open or replace an existing database.
        using (File.Open(Path.Combine(path, "fulfildesk.db"), FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        Protect(path);
        return path;
    }

    private static string? SolutionContentRoot()
    {
        var solution = new DirectoryInfo(AppContext.BaseDirectory);
        while (solution != null && !(File.Exists(Path.Combine(solution.FullName, "FulfilDesk.slnx")) &&
               File.Exists(Path.Combine(solution.FullName, "src", "FulfilDesk.Web", "FulfilDesk.Web.csproj"))))
            solution = solution.Parent;
        return solution == null ? null : Path.Combine(solution.FullName, "src", "FulfilDesk.Web");
    }

    public static void Protect(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        foreach (var file in Directory.EnumerateFiles(path, "fulfildesk.db*"))
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}
