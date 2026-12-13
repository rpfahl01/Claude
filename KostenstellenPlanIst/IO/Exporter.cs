using System;
using System.Collections.Generic;
using System.Linq;
using PlanIst.Model;

namespace PlanIst.IO
{
    /// <summary>Export aller Plan- und Ist-Werte nach .xlsx.</summary>
    public static class Exporter
    {
        public static (int values, int costCenters) Export(DataStore ds, string path)
        {
            var w = new XlsxWriter();
            var werte = new XlsxWriter.Sheet
            {
                Name = "Plan-Ist",
                ColumnWidths = new double[] { 14, 30, 20, 8, 8, 10, 16, 16, 16 },
                NumberColumns = new[] { 6, 7, 8 },
            };
            werte.Rows.Add(new object[] { "Kostenstelle", "Name", "Gruppe", "Jahr", "Monat", "Monatsname", "Plan", "Ist", "Abweichung" });
            var order = ds.CostCenters.Select((k, i) => (k.Nr, i)).ToDictionary(x => x.Nr, x => x.i);
            int n = 0;
            foreach (var kv in ds.Values
                .OrderBy(kv => order.TryGetValue(kv.Key.nr, out var i) ? i : int.MaxValue)
                .ThenBy(kv => kv.Key.nr, System.StringComparer.Ordinal)
                .ThenBy(kv => kv.Key.year).ThenBy(kv => kv.Key.month))
            {
                var k = ds.FindCostCenter(kv.Key.nr);
                var v = kv.Value;
                object nrCell = long.TryParse(kv.Key.nr, out var ln) && ln.ToString() == kv.Key.nr ? (object)ln : kv.Key.nr;
                werte.Rows.Add(new object[]
                {
                    nrCell, k?.Name ?? "", k?.Group ?? "", kv.Key.year, kv.Key.month, Fmt.MonthShort[kv.Key.month],
                    v.Plan.HasValue ? (object)v.Plan.Value : null,
                    v.Ist.HasValue ? (object)v.Ist.Value : null,
                    v.Plan.HasValue && v.Ist.HasValue ? (object)Math.Round(v.Ist.Value - v.Plan.Value, 2) : null,
                });
                n++;
            }
            w.Sheets.Add(werte);

            var kst = new XlsxWriter.Sheet { Name = "Kostenstellen", ColumnWidths = new double[] { 14, 34, 22 } };
            kst.Rows.Add(new object[] { "Kostenstelle", "Name", "Gruppe" });
            foreach (var k in ds.CostCenters)
                kst.Rows.Add(new object[] { long.TryParse(k.Nr, out var l) && l.ToString() == k.Nr ? (object)l : k.Nr, k.Name ?? "", k.Group ?? "" });
            w.Sheets.Add(kst);

            if (ds.Comments.Count > 0)
            {
                var cm = new XlsxWriter.Sheet { Name = "Kommentare", ColumnWidths = new double[] { 26, 8, 12, 70 } };
                cm.Rows.Add(new object[] { "Objekt", "Jahr", "Monat", "Kommentar" });
                foreach (var c in ds.Comments.OrderBy(c => c.Year).ThenBy(c => c.Object).ThenBy(c => c.Month))
                    cm.Rows.Add(new object[] { Selection.FromObject(c.Object).Title(ds), c.Year, c.Month == 0 ? "kumuliert" : Fmt.MonthShort[c.Month], c.Text });
                w.Sheets.Add(cm);
            }
            w.Save(path);
            return (n, ds.CostCenters.Count);
        }
    }
}
