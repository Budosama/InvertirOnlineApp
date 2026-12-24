using System.Text.Json;

namespace InvertirOnlineApp.Services.Data
{
    /// <summary>
    /// Respeta los límites de los planes gratuitos en lugar de esperar un tiempo fijo:
    /// Twelve Data 8 por minuto / 800 por día; Alpha Vantage 5 por minuto / 25 por día.
    /// El conteo diario se guarda en disco (se reinicia a las 00:00 UTC).
    /// </summary>
    public class ApiQuota
    {
        public record Limits(int PerMinute, int PerDay);

        public static readonly Limits TwelveData = new(8, 800);
        public static readonly Limits AlphaVantage = new(5, 25);

        private readonly string _file;
        private readonly object _sync = new();
        private readonly Dictionary<string, Queue<DateTime>> _minute = new();
        private readonly Dictionary<string, SemaphoreSlim> _gates = new();
        private Dictionary<string, int> _day = new();
        private DateTime _dayUtc;

        public ApiQuota(IWebHostEnvironment env)
        {
            var dir = Path.Combine(env.ContentRootPath, "App_Data");
            Directory.CreateDirectory(dir);
            _file = Path.Combine(dir, "quota.json");
            Load();
        }

        public int UsedToday(string provider)
        {
            lock (_sync) { Roll(); return _day.GetValueOrDefault(provider); }
        }

        public bool HasDailyBudget(string provider, Limits limits, int needed = 1) =>
            UsedToday(provider) + needed <= limits.PerDay;

        /// <summary>
        /// Espera hasta que haya lugar en la ventana de 1 minuto y reserva una llamada.
        /// Devuelve false si se agotó el cupo diario (no espera hasta mañana).
        /// </summary>
        public async Task<bool> AcquireAsync(string provider, Limits limits, CancellationToken ct = default)
        {
            SemaphoreSlim gate;
            lock (_sync)
            {
                if (!_gates.TryGetValue(provider, out gate!)) _gates[provider] = gate = new SemaphoreSlim(1, 1);
            }
            await gate.WaitAsync(ct);
            try
            {
                while (true)
                {
                    TimeSpan wait;
                    lock (_sync)
                    {
                        Roll();
                        if (_day.GetValueOrDefault(provider) >= limits.PerDay) return false;
                        if (!_minute.TryGetValue(provider, out var q)) _minute[provider] = q = new Queue<DateTime>();
                        while (q.Count > 0 && DateTime.UtcNow - q.Peek() > TimeSpan.FromMinutes(1)) q.Dequeue();
                        if (q.Count < limits.PerMinute)
                        {
                            q.Enqueue(DateTime.UtcNow);
                            _day[provider] = _day.GetValueOrDefault(provider) + 1;
                            Save();
                            return true;
                        }
                        wait = TimeSpan.FromMinutes(1) - (DateTime.UtcNow - q.Peek()) + TimeSpan.FromMilliseconds(250);
                    }
                    await Task.Delay(wait, ct);
                }
            }
            finally { gate.Release(); }
        }

        /// <summary>Devuelve una llamada que no llegó al proveedor (error de conexión).</summary>
        public void Refund(string provider)
        {
            lock (_sync) { Roll(); if (_day.GetValueOrDefault(provider) > 0) { _day[provider]--; Save(); } }
        }

        /// <summary>Marca el día como agotado (cuando el proveedor ya avisó que no hay más cupo).</summary>
        public void MarkExhausted(string provider, Limits limits)
        {
            lock (_sync) { Roll(); _day[provider] = limits.PerDay; Save(); }
        }

        private void Roll()
        {
            if (_dayUtc != DateTime.UtcNow.Date) { _dayUtc = DateTime.UtcNow.Date; _day = new(); }
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(_file)) { _dayUtc = DateTime.UtcNow.Date; return; }
                var s = JsonSerializer.Deserialize<State>(File.ReadAllText(_file));
                _dayUtc = s?.Day ?? DateTime.UtcNow.Date;
                _day = s?.Used ?? new();
                Roll();
            }
            catch { _dayUtc = DateTime.UtcNow.Date; }
        }

        private void Save()
        {
            try { File.WriteAllText(_file, JsonSerializer.Serialize(new State { Day = _dayUtc, Used = _day })); } catch { }
        }

        private class State
        {
            public DateTime Day { get; set; }
            public Dictionary<string, int> Used { get; set; } = new();
        }
    }
}
