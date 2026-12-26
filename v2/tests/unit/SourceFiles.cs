namespace DiplomacyCoopCompat.Tests;

// Reads the module's source for the few things that only the real game could run.
internal static class SourceFiles
{
    // One file of the module, by its path from the v2 folder.
    public static string Read(string relativePath)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "DiplomacyCoopCompat.csproj")))
            directory = directory.Parent;
        return File.ReadAllText(Path.Combine(directory?.FullName ?? throw new InvalidOperationException("The v2 folder was not found."), relativePath));
    }

    // The text of one method, from its signature to its closing brace.
    public static string Method(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature + " was not found.");
        var open = source.IndexOf('{', start);
        var depth = 0;
        for (var i = open; i < source.Length; i++)
        {
            if (source[i] == '{')
                depth++;
            else if (source[i] == '}' && --depth == 0)
                return source[start..(i + 1)];
        }

        throw new InvalidOperationException(signature + " has no closing brace.");
    }
}
