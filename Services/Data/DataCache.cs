using System.Collections.Concurrent;
using System.Text.Json;

namespace InvertirOnlineApp.Services.Data
{
    /// <summary>
    /// Caché en memoria + disco (App_Data/cache). Sobrevive reinicios, así no se gasta el cupo
    /// diario de Alpha Vantage / Twelve Data cada vez que se recarga una página.
    /// Si el proveedor falla, devuelve el último dato guardado aunque esté vencido (y lo marca).
    /// </summary>
    public class DataCache
    {
        private readonly string _dir;
        private readonly ConcurrentDictionary<string, (DateTime savedUtc, string json)> _mem = new();
        private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();
        private readonly ILogger<DataCache> _log;

        public DataCache(IWebHostEnvironment env, ILogger<DataCache> log)
        {
            _dir = Path.Combine(env.ContentRootPath, "App_Data", "cache");
            Directory.CreateDirectory(_dir);
            _log = log;
        }

        public record Result<T>(T? Value, DateTime? SavedUtc, bool Stale);

        private string FileFor(string key) =>
            Path.Combine(_dir, string.Concat(key.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_')) + ".json");

        public Result<T> Peek<T>(string key)
        {
            var entry = Read(key);
            if (entry == null) return new Result<T>(default, null, true);
            return new Result<T>(JsonSerializer.Deserialize<T>(entry.Value.json), entry.Value.savedUtc, true);
        }

        public async Task<Result<T>> GetOrCreateAsync<T>(string key, TimeSpan ttl, Func<Task<T?>> factory)
        {
            var cached = Read(key);
            if (cached != null && DateTime.UtcNow - cached.Value.savedUtc < ttl)
                return new Result<T>(JsonSerializer.Deserialize<T>(cached.Value.json), cached.Value.savedUtc, false);

            var gate = _locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync();
            try
            {
                cached = Read(key);
                if (cached != null && DateTime.UtcNow - cached.Value.savedUtc < ttl)
                    return new Result<T>(JsonSerializer.Deserialize<T>(cached.Value.json), cached.Value.savedUtc, false);

                T? fresh = default;
                try { fresh = await factory(); }
                catch (Exception ex) { _log.LogWarning(ex, "Fallo al actualizar {Key}", key); }

                if (fresh != null)
                {
                    Write(key, fresh);
                    return new Result<T>(fresh, DateTime.UtcNow, false);
                }
                if (cached != null)
                    return new Result<T>(JsonSerializer.Deserialize<T>(cached.Value.json), cached.Value.savedUtc, true);
                return new Result<T>(default, null, true);
            }
            finally { gate.Release(); }
        }

        private (DateTime savedUtc, string json)? Read(string key)
        {
            if (_mem.TryGetValue(key, out var m)) return m;
            var f = FileFor(key);
            if (!File.Exists(f)) return null;
            try
            {
                var entry = (File.GetLastWriteTimeUtc(f), File.ReadAllText(f));
                _mem[key] = entry;
                return entry;
            }
            catch { return null; }
        }

        private void Write<T>(string key, T value)
        {
            var json = JsonSerializer.Serialize(value);
            var now = DateTime.UtcNow;
            _mem[key] = (now, json);
            try
            {
                var f = FileFor(key);
                File.WriteAllText(f, json);
                File.SetLastWriteTimeUtc(f, now);
            }
            catch (Exception ex) { _log.LogWarning(ex, "No se pudo guardar la caché {Key}", key); }
        }
    }
}
