using InvertirOnlineApp.Models;

namespace InvertirOnlineApp.Services.Analysis
{
    /// <summary>
    /// Calcula el reporte técnico a partir de las velas. No accede a la red: se puede testear solo.
    ///
    /// Puntaje = promedio ponderado de 5 pilares (0 a 100):
    ///   Tendencia 30% · Momentum 25% · Fuerza relativa 20% · Riesgo 15% · Volumen 10%.
    /// Si un pilar no se puede calcular (p. ej. cripto sin volumen) se excluye y se reparten los pesos.
    /// </summary>
    public static class TechnicalEngine
    {
        public static TechnicalReport Build(IReadOnlyList<Candle> x, IReadOnlyList<Candle>? benchmark, bool includeChart)
        {
            using var _ = CultureScope.EsAr();
            var r = new TechnicalReport();
            if (x.Count < 60)
            {
                r.Error = "Historia insuficiente (menos de 60 ruedas).";
                return r;
            }

            var c = x.Select(k => k.Close).ToList();
            decimal price = c[^1];
            r.Price = price;
            r.LastBar = x[^1].Date;
            r.ChangeDay = Pct(price, c[^2]);
            r.Return1M = Indicators.Return(c, 21);
            r.Return3M = Indicators.Return(c, 63);
            r.Return6M = Indicators.Return(c, 126);
            r.Return1Y = Indicators.Return(c, 252);
            var year = x.Skip(Math.Max(0, x.Count - 252)).ToList();
            r.High52 = year.Max(k => k.High);
            r.Low52 = year.Min(k => k.Low);
            r.FromHigh52 = Pct(price, r.High52.Value);

            var sma20 = Indicators.Sma(c, 20);
            var sma50 = Indicators.Sma(c, 50);
            var sma200 = Indicators.Sma(c, 200);
            var ema20 = Indicators.Ema(c, 20);
            r.Sma20 = sma20.Last(); r.Sma50 = sma50.Last(); r.Sma200 = sma200.Last(); r.Ema20 = ema20.Last();
            if (r.Sma50 > 0) r.DistSma50 = Pct(price, r.Sma50.Value);
            if (r.Sma200 > 0) r.DistSma200 = Pct(price, r.Sma200.Value);
            var s200Ago = sma200.Ago(20);
            if (r.Sma200.HasValue && s200Ago.HasValue) r.Sma200Rising = r.Sma200 > s200Ago;

            // Último cruce de SMA50 con SMA200 (dorado o de la muerte)
            for (int i = c.Count - 1; i > 0; i--)
            {
                if (sma50[i] == null || sma200[i] == null || sma50[i - 1] == null || sma200[i - 1] == null) break;
                bool above = sma50[i] > sma200[i], prevAbove = sma50[i - 1] > sma200[i - 1];
                if (above != prevAbove) { r.BarsSinceCross = c.Count - 1 - i; r.GoldenCross = above; break; }
            }

            var adx = Indicators.Adx(x);
            r.Adx = adx.Adx.Last(); r.PlusDi = adx.PlusDi.Last(); r.MinusDi = adx.MinusDi.Last();

            var rsi = Indicators.Rsi(c);
            r.Rsi = rsi.Last();
            var macd = Indicators.Macd(c);
            r.Macd = macd.Macd.Last(); r.MacdSignal = macd.Signal.Last(); r.MacdHist = macd.Histogram.Last();
            var h3 = macd.Histogram.Ago(3);
            if (r.MacdHist.HasValue && h3.HasValue) r.MacdHistRising = r.MacdHist > h3;

            var bb = Indicators.Bollinger(c);
            r.BollUpper = bb.Upper.Last(); r.BollLower = bb.Lower.Last();
            if (r.BollUpper > r.BollLower) r.PercentB = (price - r.BollLower!.Value) / (r.BollUpper!.Value - r.BollLower.Value) * 100;

            var atr = Indicators.Atr(x);
            r.Atr = atr.Last();
            if (r.Atr.HasValue) r.AtrPct = r.Atr / price * 100;
            r.VolatilityAnnual = Indicators.AnnualizedVolatility(c, 60);
            r.MaxDrawdown1Y = Indicators.MaxDrawdown(c, 252);

            // Volumen: relativo (5 ruedas vs 50) y acumulación (volumen en subas / volumen en bajas, 20 ruedas)
            if (x.Skip(x.Count - 50).All(k => k.Volume > 0))
            {
                var v5 = x.Skip(x.Count - 5).Average(k => k.Volume);
                var v50 = x.Skip(x.Count - 50).Average(k => k.Volume);
                if (v50 > 0) r.RelativeVolume = v5 / v50;
                decimal up = 0, down = 0;
                for (int i = x.Count - 20; i < x.Count; i++)
                {
                    if (x[i].Close > x[i - 1].Close) up += x[i].Volume;
                    else if (x[i].Close < x[i - 1].Close) down += x[i].Volume;
                }
                if (down > 0) r.UpDownVolume = up / down;
            }

            // Fuerza relativa vs S&P 500 (alineado por fecha)
            if (benchmark != null && benchmark.Count > 130)
            {
                r.RelStrength3M = RelativeReturn(x, benchmark, 63);
                r.RelStrength6M = RelativeReturn(x, benchmark, 126);
            }

            // Niveles y stop
            var (sup, res) = Indicators.Levels(x);
            r.Supports = sup; r.Resistances = res;
            if (r.Atr.HasValue)
            {
                var atrStop = price - 2 * r.Atr.Value;
                // Si hay un soporte entre el stop por ATR y el precio, el stop va justo debajo del soporte.
                var nearSupport = sup.FirstOrDefault(s => s > atrStop && s < price * 0.99m);
                r.StopLoss = nearSupport > 0 ? nearSupport - 0.5m * r.Atr.Value : atrStop;
                r.RiskToStopPct = (price - r.StopLoss) / price * 100;
            }
            r.Target = res.FirstOrDefault(t => t > price * 1.02m);
            if (r.Target == 0) r.Target = null;
            if (r.Target.HasValue && r.StopLoss.HasValue && price > r.StopLoss)
                r.RewardRisk = (r.Target - price) / (price - r.StopLoss);

            Score(r);

            if (includeChart) r.Chart = BuildChart(x, sma50, sma200, bb, rsi, macd, 260);
            return r;
        }

        private static decimal Pct(decimal a, decimal b) => b == 0 ? 0 : (a / b - 1) * 100;

        private static decimal? RelativeReturn(IReadOnlyList<Candle> x, IReadOnlyList<Candle> bench, int days)
        {
            if (x.Count <= days) return null;
            var start = x[x.Count - 1 - days].Date;
            var b0 = bench.LastOrDefault(k => k.Date <= start);
            var b1 = bench.LastOrDefault(k => k.Date <= x[^1].Date);
            if (b0 == null || b1 == null || b0.Close == 0) return null;
            var mine = Pct(x[^1].Close, x[x.Count - 1 - days].Close);
            return mine - Pct(b1.Close, b0.Close);
        }

        private static int Clamp(decimal v) => (int)Math.Round(Math.Max(0, Math.Min(100, v)));

        private static void Score(TechnicalReport r)
        {
            var pos = r.Positives;
            var neg = r.Negatives;
            decimal price = r.Price!.Value;

            // ---------- Tendencia ----------
            decimal t = 50;
            if (r.Sma200.HasValue)
            {
                if (price > r.Sma200) { t += 15; pos.Add($"Precio {r.DistSma200:0.#}% arriba de la media de 200 ruedas (tendencia de fondo alcista)."); }
                else { t -= 15; neg.Add($"Precio {Math.Abs(r.DistSma200 ?? 0):0.#}% debajo de la media de 200 ruedas (tendencia de fondo bajista)."); }
            }
            if (r.Sma50.HasValue && r.Sma200.HasValue) t += r.Sma50 > r.Sma200 ? 10 : -10;
            if (r.Sma50.HasValue) t += price > r.Sma50 ? 10 : -10;
            if (r.Sma200Rising == true) t += 8; else if (r.Sma200Rising == false) t -= 8;
            if (r.Ema20.HasValue) t += price > r.Ema20 ? 5 : -5;
            if (r.Adx >= 25)
            {
                bool bull = r.PlusDi > r.MinusDi;
                t += bull ? 7 : -7;
                (bull ? pos : neg).Add($"ADX {r.Adx:0}: tendencia {(bull ? "alcista" : "bajista")} con fuerza.");
            }
            if (r.BarsSinceCross <= 20 && r.GoldenCross.HasValue)
                (r.GoldenCross.Value ? pos : neg).Add(r.GoldenCross.Value
                    ? $"Cruce dorado hace {r.BarsSinceCross} ruedas (la media de 50 pasó arriba de la de 200)."
                    : $"Cruce de la muerte hace {r.BarsSinceCross} ruedas (la media de 50 pasó debajo de la de 200).");
            var trend = new Pillar { Name = "Tendencia", Score = Clamp(t), Weight = 0.30m };

            // ---------- Momentum ----------
            decimal m = 50;
            if (r.Rsi.HasValue)
            {
                var rsi = r.Rsi.Value;
                if (rsi >= 50 && rsi <= 70) { m += 20; pos.Add($"RSI {rsi:0} en zona de fuerza sana (50-70)."); }
                else if (rsi > 70 && rsi <= 80) { m += 5; neg.Add($"RSI {rsi:0}: sobrecomprado, conviene no perseguir el precio."); }
                else if (rsi > 80) { m -= 10; neg.Add($"RSI {rsi:0}: muy sobrecomprado, riesgo alto de corrección."); }
                else if (rsi >= 40) m += 5;
                else if (rsi >= 30) { m -= 10; neg.Add($"RSI {rsi:0}: momentum débil."); }
                else { m -= 15; neg.Add($"RSI {rsi:0}: sobrevendido. Puede rebotar, pero todavía no hay señal de giro."); }
            }
            if (r.Macd.HasValue && r.MacdSignal.HasValue)
            {
                if (r.Macd > r.MacdSignal) { m += 12; pos.Add("MACD arriba de su señal (impulso alcista)."); }
                else { m -= 12; neg.Add("MACD debajo de su señal (impulso bajista)."); }
            }
            if (r.MacdHistRising == true) m += 8; else if (r.MacdHistRising == false) m -= 8;
            if (r.Return3M.HasValue) m += r.Return3M > 0 ? 10 : -10;
            var momentum = new Pillar { Name = "Momentum", Score = Clamp(m), Weight = 0.25m };

            // ---------- Fuerza relativa ----------
            Pillar rel;
            if (r.RelStrength3M.HasValue || r.RelStrength6M.HasValue)
            {
                decimal f = 50 + 1.5m * (r.RelStrength3M ?? 0) + 0.75m * (r.RelStrength6M ?? 0);
                if (r.FromHigh52 >= -5) { f += 10; pos.Add($"Cerca de máximos de 52 semanas ({r.FromHigh52:0.#}%)."); }
                if (r.RelStrength6M > 5) pos.Add($"Le gana al S&P 500 por {r.RelStrength6M:0.#} puntos en 6 meses.");
                else if (r.RelStrength6M < -5) neg.Add($"Pierde contra el S&P 500 por {Math.Abs(r.RelStrength6M.Value):0.#} puntos en 6 meses.");
                rel = new Pillar { Name = "Fuerza relativa", Score = Clamp(f), Weight = 0.20m, Summary = "vs S&P 500" };
            }
            else
            {
                decimal f = 50 + (r.Return6M ?? 0) / 1.5m;
                if (r.FromHigh52 >= -5) f += 10;
                rel = new Pillar { Name = "Fuerza relativa", Score = r.Return6M.HasValue ? Clamp(f) : null, Weight = 0.20m, Summary = "retorno propio a 6 meses" };
            }

            // ---------- Riesgo (más alto = menos riesgo) ----------
            Pillar risk = new() { Name = "Riesgo", Weight = 0.15m };
            if (r.VolatilityAnnual.HasValue)
            {
                var v = r.VolatilityAnnual.Value;
                decimal k = v < 20 ? 85 : v < 30 ? 70 : v < 45 ? 55 : v < 60 ? 40 : 25;
                if (r.MaxDrawdown1Y > -15) k += 10;
                else if (r.MaxDrawdown1Y < -40) { k -= 15; neg.Add($"Cayó hasta {r.MaxDrawdown1Y:0}% desde un máximo en el último año."); }
                if (v >= 60) neg.Add($"Volatilidad anual muy alta ({v:0}%): usá posiciones chicas.");
                risk.Score = Clamp(k);
                risk.Summary = $"volatilidad {v:0}% anual";
            }

            // ---------- Volumen ----------
            Pillar vol = new() { Name = "Volumen", Weight = 0.10m };
            if (r.UpDownVolume.HasValue)
            {
                var ud = r.UpDownVolume.Value;
                decimal k = ud > 1.3m ? 75 : ud > 1m ? 60 : ud > 0.8m ? 45 : 30;
                if (r.RelativeVolume > 1.5m && r.ChangeDay > 0) k += 10;
                if (ud > 1.3m) pos.Add("Más volumen en las subas que en las bajas (acumulación).");
                else if (ud < 0.8m) neg.Add("Más volumen en las bajas que en las subas (distribución).");
                vol.Score = Clamp(k);
            }

            r.Pillars = new List<Pillar> { trend, momentum, rel, risk, vol };
            var valid = r.Pillars.Where(p => p.Score.HasValue).ToList();
            var wsum = valid.Sum(p => p.Weight);
            r.Score = wsum == 0 ? 0 : Clamp(valid.Sum(p => p.Score!.Value * p.Weight) / wsum);

            // ---------- Situación y señal ----------
            bool up = r.Sma200.HasValue ? price > r.Sma200 : r.Sma50.HasValue && price > r.Sma50;
            r.Overextended = r.Rsi > 75 || r.DistSma50 > 15 || r.PercentB > 105;
            bool pullback = up && r.Sma50.HasValue && price <= r.Sma50 * 1.03m && price >= r.Sma50 * 0.95m && r.Rsi < 55;

            if (up && r.Overextended) r.Setup = "Alcista, pero estirada";
            else if (pullback) r.Setup = "Retroceso dentro de tendencia alcista";
            else if (up && trend.Score >= 65) r.Setup = "Tendencia alcista sana";
            else if (!up && r.Macd > r.MacdSignal && r.Rsi > 45) r.Setup = "Intento de giro alcista";
            else if (!up && trend.Score <= 35) r.Setup = "Tendencia bajista";
            else r.Setup = "Lateral / sin tendencia clara";

            if (pullback) pos.Add("Retrocedió a la zona de la media de 50 sin romper la tendencia: suele ser mejor punto de entrada.");

            (r.Signal, r.SignalTone) = r.Score switch
            {
                >= 70 when r.Overextended => ("Esperar retroceso", "warn"),
                >= 70 => ("Comprar", "good"),
                >= 55 when up => ("Acumular", "good"),
                >= 45 => ("Mantener", "neutral"),
                >= 35 => ("Reducir", "warn"),
                _ => ("Evitar", "bad"),
            };
            if (pullback && r.Score >= 50) (r.Signal, r.SignalTone) = ("Comprar en zona de soporte", "good");
        }

        private static ChartSeries BuildChart(IReadOnlyList<Candle> x, decimal?[] sma50, decimal?[] sma200,
            Indicators.BollingerResult bb, decimal?[] rsi, Indicators.MacdResult macd, int bars)
        {
            int s = Math.Max(0, x.Count - bars);
            decimal? R(decimal? v) => v.HasValue ? Math.Round(v.Value, 4) : null;
            var ch = new ChartSeries();
            for (int i = s; i < x.Count; i++)
            {
                ch.Dates.Add(x[i].Date.ToString("yyyy-MM-dd"));
                ch.Open.Add(x[i].Open); ch.High.Add(x[i].High); ch.Low.Add(x[i].Low); ch.Close.Add(x[i].Close);
                ch.Volume.Add(x[i].Volume);
                ch.Sma50.Add(R(sma50[i])); ch.Sma200.Add(R(sma200[i]));
                ch.BollUpper.Add(R(bb.Upper[i])); ch.BollLower.Add(R(bb.Lower[i]));
                ch.Rsi.Add(R(rsi[i]));
                ch.Macd.Add(R(macd.Macd[i])); ch.MacdSignal.Add(R(macd.Signal[i])); ch.MacdHist.Add(R(macd.Histogram[i]));
            }
            return ch;
        }
    }
}
