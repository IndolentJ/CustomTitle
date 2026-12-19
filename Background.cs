namespace CustomTitle;

internal static class Background
{
    internal static async Task<byte[]> ReadAsync(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await using Stream input = string.IsNullOrEmpty(path)
            ? typeof(Background).Assembly.GetManifestResourceStream("CustomTitle.Festive.png")
                ?? throw new InvalidDataException("Bundled image missing. Reinstall Custom Title.")
            : OpenLocal(path);
        if (input.Length is <= 0 or > 67108864) throw new InvalidDataException("Choose a nonempty image up to 64 MiB.");
        var data = new byte[(int)input.Length];
        await input.ReadExactlyAsync(data, token).ConfigureAwait(false);
        return data;
    }

    private static Stream OpenLocal(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || !Policy.Supported(path))
            throw new InvalidDataException("Select a local PNG, JPEG or WebP file.");
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
    }
}