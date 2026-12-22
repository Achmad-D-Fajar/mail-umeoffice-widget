using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Google.Apis.Util.Store;

namespace RetroInboxWidget.Services;

public sealed class DpapiDataStore : IDataStore
{
    private readonly string _folder;

    public DpapiDataStore(string folder)
    {
        _folder = folder;
        Directory.CreateDirectory(_folder);
    }

    public Task StoreAsync<T>(string key, T value)
    {
        var path = GetFilePath(key);
        var json = JsonSerializer.Serialize(value);
        var plainBytes = Encoding.UTF8.GetBytes(json);
        var protectedBytes = ProtectedData.Protect(plainBytes, null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(path, protectedBytes);
        return Task.CompletedTask;
    }

    public Task DeleteAsync<T>(string key)
    {
        var path = GetFilePath(key);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
        return Task.CompletedTask;
    }

    public Task<T> GetAsync<T>(string key)
    {
        var path = GetFilePath(key);
        if (!File.Exists(path))
        {
            return Task.FromResult(default(T)!);
        }

        try
        {
            var protectedBytes = File.ReadAllBytes(path);
            var plainBytes = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
            var json = Encoding.UTF8.GetString(plainBytes);
            var result = JsonSerializer.Deserialize<T>(json);
            return Task.FromResult(result!);
        }
        catch
        {
            return Task.FromResult(default(T)!);
        }
    }

    public Task ClearAsync()
    {
        if (Directory.Exists(_folder))
        {
            foreach (var file in Directory.GetFiles(_folder, "*.bin"))
            {
                File.Delete(file);
            }
        }
        return Task.CompletedTask;
    }

    public bool HasTokenForKey(string key) => File.Exists(GetFilePath(key));

    private string GetFilePath(string key)
    {
        var safeHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
        return Path.Combine(_folder, $"{safeHash}.bin");
    }
}
