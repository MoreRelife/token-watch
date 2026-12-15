using System;
using System.IO;
using System.Text.Json;

namespace TokenWatch.Core;

public sealed class StorageService(string root)
{
    public string DirectoryPath => root;
    public static StorageService Local => new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexTokenWatch"));
    static readonly JsonSerializerOptions Format = new() { WriteIndented = true, IgnoreReadOnlyProperties = true };
    public T Load<T>(string name) where T : class, new()
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(root, name)), Format) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public bool Save<T>(string name, T data)
    {
        string file = Path.Combine(root, name), temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(root);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, data, Format);
                stream.Flush(true);
            }
            File.Move(temp, file, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            try { File.Delete(temp); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }
}
