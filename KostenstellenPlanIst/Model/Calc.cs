using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PlanIst.Model
{
    public enum Unit { EUR = 0, TEUR = 1, MioEUR = 2 }

    /// <summary>Monatsreihe (Index 1..12) für eine Auswahl und ein Jahr.</summary>
    public sealed class Series
    {
        public readonly double?[] Plan = new double?[13];
        public readonly double?[] Ist = new double?[13];

        public static Series Of(DataStore ds, IEnumerable<CostCenter> members, int year)
        {
            var s = new Series();
            var nrs = new HashSet<string>(members.Select(k => k.Nr));
            foreach (var kv in ds.Values)
            {
                if (kv.Key.year != year || !nrs.Contains(kv.Key.nr)) continue;
                int m = kv.Key.month;
                if (kv.Value.Plan.HasValue) s.Plan[m] = (s.Plan[m] ?? 0) + kv.Value.Plan.Value;
                if (kv.Value.Ist.HasValue) s.Ist[m] = (s.Ist[m] ?? 0) + kv.Value.Ist.Value;
            }
            return s;
        }

        public static Series Of(DataStore ds, Selection sel, int year) => Of(ds, sel.Members(ds), year);

        public int LastIstMonth
        {
            get { for (int m = 12; m >= 1; m--) if (Ist[m].HasValue) return m; return 0; }
        }

        public double PlanSum(int from, int to) { double s = 0; for (int m = from; m <= to; m++) s += Plan[m] ?? 0; return s; }
        public double IstSum(int from, int to) { double s = 0; for (int m = from; m <= to; m++) s += Ist[m] ?? 0; return s; }
        public bool AnyIst(int from, int to) { for (int m = from; m <= to; m++) if (Ist[m].HasValue) return true; return false; }
        public bool AnyPlan(int from, int to) { for (int m = from; m <= to; m++) if (Plan[m].HasValue) return true; return false; }
    }

    /// <summary>Kennzahlen einer Auswahl bis zum Monat „bis“.</summary>
    public sealed class Analysis
    {
        public Series Cur, Prev;
        public int Year, UpTo;
        public double AcCum, PlCum, PlYear, RestPl, Fc;
        public bool HasAc;
        // Vorjahresvergleich
        public double AcCmp, PyCmp;
        public int CmpMonths, AcMonths;

        public static Analysis Of(DataStore ds, Selection sel, int year, int upTo)
        {
            var members = sel.Members(ds).ToList();
            var a = new Analysis
            {
                Year = year,
                Cur = Series.Of(ds, members, year),
                Prev = Series.Of(ds, members, year - 1),
            };
            a.Compute(upTo);
            return a;
        }

        public static Analysis Of(Series cur, Series prev, int year, int upTo)
        {
            var a = new Analysis { Year = year, Cur = cur, Prev = prev };
            a.Compute(upTo);
            return a;
        }

        private void Compute(int upTo)
        {
            UpTo = Math.Max(0, Math.Min(12, upTo));
            AcCum = Cur.IstSum(1, UpTo);
            PlCum = Cur.PlanSum(1, UpTo);
            PlYear = Cur.PlanSum(1, 12);
            RestPl = Cur.PlanSum(UpTo + 1, 12);
            Fc = AcCum + RestPl;
            HasAc = Cur.AnyIst(1, UpTo);
            for (int m = 1; m <= UpTo; m++)
            {
                if (!Cur.Ist[m].HasValue) continue;
                AcMonths++;
                if (Prev.Ist[m].HasValue)
                {
                    CmpMonths++;
                    AcCmp += Cur.Ist[m].Value;
                    PyCmp += Prev.Ist[m].Value;
                }
            }
        }

        public int RestMonths => 12 - UpTo;
        public double DeltaCum => AcCum - PlCum;
        public double? DeltaCumPct => Pct(DeltaCum, PlCum);
        /// <summary>Jahr: FC gegen PL, bei vollem Ist AC gegen PL.</summary>
        public double YearValue => UpTo >= 12 ? AcCum : Fc;
        public double DeltaYear => YearValue - PlYear;
        public double? DeltaYearPct => Pct(DeltaYear, PlYear);
        public double RestBudget => PlYear - AcCum;
        public double? RestPerMonth => RestMonths > 0 ? RestBudget / RestMonths : (double?)null;
        public double? PlanPerMonth => RestMonths > 0 ? RestPl / RestMonths : (double?)null;

        public static double? Pct(double delta, double baseValue) =>
            Math.Abs(baseValue) < 1e-9 ? (double?)null : delta / Math.Abs(baseValue) * 100.0;

        /// <summary>Ist-Monat einer Monatsspalte (nur bis „bis“).</summary>
        public double? AcMonth(int m) => m <= UpTo ? Cur.Ist[m] : null;
    }

    /// <summary>Zahlenformat (deutsch) in der gewählten Einheit.</summary>
    public static class Fmt
    {
        public static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
        public const string Minus = "−";

        public static double Divisor(Unit u) => u == Unit.EUR ? 1 : u == Unit.TEUR ? 1000 : 1_000_000;
        public static int Decimals(Unit u) => u == Unit.EUR ? 0 : u == Unit.TEUR ? 1 : 2;
        public static string UnitName(Unit u) => u == Unit.EUR ? "EUR" : u == Unit.TEUR ? "TEUR" : "Mio. EUR";

        public static double Scaled(double v, Unit u) => v / Divisor(u);

        /// <summary>Kaufmännisch runden (0,35 → 0,4), ohne Binärfehler.</summary>
        public static double R(double v, int d)
        {
            if (double.IsNaN(v) || double.IsInfinity(v) || Math.Abs(v) > 7.9e27) return Math.Round(v, d);
            return (double)Math.Round(Math.Round((decimal)v, 9), d, MidpointRounding.AwayFromZero);
        }

        public static string Num(double v, Unit u)
        {
            var r = R(Scaled(v, u), Decimals(u));
            if (r == 0) r = 0; // -0 vermeiden
            var s = Math.Abs(r).ToString("N" + Decimals(u), De);
            return r < 0 ? Minus + s : s;
        }

        public static string Signed(double v, Unit u)
        {
            var r = R(Scaled(v, u), Decimals(u));
            if (r == 0) return Math.Abs(r).ToString("N" + Decimals(u), De);
            return (r > 0 ? "+" : Minus) + Math.Abs(r).ToString("N" + Decimals(u), De);
        }

        public static string Pct(double? p)
        {
            if (!p.HasValue) return "–";
            var r = R(p.Value, 1);
            if (r == 0) return "0,0";
            return (r > 0 ? "+" : Minus) + Math.Abs(r).ToString("N1", De);
        }

        /// <summary>Gerundet keine Abweichung → neutral.</summary>
        public static bool IsZero(double v, Unit u) => R(Scaled(v, u), Decimals(u)) == 0;
        public static bool IsZeroPct(double? p) => !p.HasValue || R(p.Value, 1) == 0;

        /// <summary>Eingabewerte in Euro (Erfassung).</summary>
        public static string Euro(double? v)
        {
            if (!v.HasValue) return "";
            var d = v.Value;
            bool whole = Math.Abs(d - Math.Round(d)) < 0.005;
            var s = Math.Abs(d).ToString(whole ? "N0" : "N2", De);
            return d < -0.004 ? Minus + s : s;
        }

        public static readonly string[] MonthShort = { "", "Jan", "Feb", "Mär", "Apr", "Mai", "Jun", "Jul", "Aug", "Sep", "Okt", "Nov", "Dez" };
        public static readonly string[] MonthLong = { "", "Januar", "Februar", "März", "April", "Mai", "Juni", "Juli", "August", "September", "Oktober", "November", "Dezember" };

        public static string Range(int from, int to)
        {
            if (to < from) return "–";
            return from == to ? MonthShort[from] : MonthShort[from] + "–" + MonthShort[to];
        }

        /// <summary>Robustes Einlesen von Zahlen (deutsch oder invariant).</summary>
        /// <summary>Ein einzelner Punkt wie in „20.000“ ist ein Tausenderpunkt (deutsche Schreibweise), „1.5“ bleibt eine Dezimalzahl.</summary>
        private static bool IsThousandsDot(string s, int dot)
        {
            var head = s.Substring(0, dot).TrimStart('-', '+');
            var tail = s.Substring(dot + 1);
            return head.Length >= 1 && head.Length <= 3 && head[0] != '0' && head.All(char.IsDigit)
                && tail.Length == 3 && tail.All(char.IsDigit);
        }

        public static bool TryParseNumber(string s, out double v)
        {
            v = 0;
            if (s == null) return false;
            s = s.Trim().Replace(" ", "").Replace(" ", "").Replace("€", "").Replace("EUR", "").Replace("'", "").Replace(Minus, "-");
            if (s.Length == 0) return false;
            bool neg = false;
            if (s.StartsWith("(") && s.EndsWith(")")) { neg = true; s = s.Substring(1, s.Length - 2); }
            if (s.EndsWith("-")) { neg = !neg; s = s.Substring(0, s.Length - 1); }
            int lastComma = s.LastIndexOf(','), lastDot = s.LastIndexOf('.');
            string norm;
            if (lastComma >= 0 && lastDot >= 0)
            {
                if (lastComma > lastDot) norm = s.Replace(".", "").Replace(',', '.');
                else norm = s.Replace(",", "");
            }
            else if (lastComma >= 0)
            {
                norm = s.Count(c => c == ',') > 1 ? s.Replace(",", "") : s.Replace(',', '.');
            }
            else if (lastDot >= 0 && s.Count(c => c == '.') > 1) norm = s.Replace(".", "");
            else if (lastDot >= 0 && IsThousandsDot(s, lastDot)) norm = s.Replace(".", "");
            else norm = s;
            if (!double.TryParse(norm, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return false;
            if (double.IsNaN(v) || double.IsInfinity(v)) return false;
            if (neg) v = -v;
            return true;
        }
    }
}
