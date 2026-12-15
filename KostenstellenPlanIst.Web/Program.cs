using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PlanIst.IO;
using PlanIst.Model;

namespace PlanIst.Web
{
    public static class Program
    {
        public static void Main(string[] args)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("de-DE");

            // Veröffentlicht (dotnet publish) liegt wwwroot neben dem Programm – dann unabhängig vom aktuellen Ordner starten
            var baseDir = AppContext.BaseDirectory;
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                Args = args.Where(a => a != "--browser").ToArray(),
                ContentRootPath = Directory.Exists(Path.Combine(baseDir, "wwwroot")) ? baseDir : null,
            });
            // Adresse: Standard http://localhost:5080, änderbar mit --urls oder ASPNETCORE_URLS
            if (string.IsNullOrEmpty(builder.Configuration["urls"]) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
                builder.WebHost.UseUrls("http://localhost:5080");
            builder.Services.ConfigureHttpJsonOptions(o =>
            {
                o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
                o.SerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict;
            });

            var dataPath = ResolveDataPath(builder.Configuration, builder.Environment.ContentRootPath);
            var store = new Store(dataPath);
            builder.Services.AddSingleton(store);

            var app = builder.Build();

            // Optionaler Zugangsschutz (für den Betrieb im Netz): PLANIST_BENUTZER und PLANIST_PASSWORT setzen.
            var user = builder.Configuration["PLANIST_BENUTZER"];
            var pass = builder.Configuration["PLANIST_PASSWORT"];
            if (!string.IsNullOrEmpty(user) && !string.IsNullOrEmpty(pass))
                app.Use(async (ctx, next) =>
                {
                    if (BasicAuthOk(ctx, user, pass)) { await next(); return; }
                    ctx.Response.Headers["WWW-Authenticate"] = "Basic realm=\"Kostenstellen PlanIst\", charset=\"UTF-8\"";
                    ctx.Response.StatusCode = 401;
                    // sichtbarer Hinweis, falls der Browser kein Anmeldefenster zeigt oder es abgebrochen wurde
                    ctx.Response.ContentType = "text/html; charset=utf-8";
                    await ctx.Response.WriteAsync("<!DOCTYPE html><html lang=\"de\"><meta charset=\"utf-8\"><title>Anmeldung erforderlich</title>" +
                        "<body style=\"font-family:Segoe UI,system-ui,sans-serif;padding:40px;color:#1d1d1f\"><h2>Anmeldung erforderlich</h2>" +
                        "<p>Diese Seite ist mit Benutzername und Passwort geschützt. Bitte die Seite neu laden und im Anmeldefenster des Browsers anmelden.</p>" +
                        "<p style=\"color:#6e6e73\">Erscheint kein Anmeldefenster, die Adresse direkt in Chrome, Edge, Firefox oder Safari öffnen (nicht in der Vorschau einer App).</p></body></html>");
                });

            app.UseDefaultFiles();
            app.UseStaticFiles();
            Api.Map(app, store);

            app.Lifetime.ApplicationStarted.Register(() =>
            {
                Console.WriteLine();
                Console.WriteLine("Kostenstellen PlanIst – Website");
                Console.WriteLine("Datendatei: " + store.FilePath);
                foreach (var u in app.Urls) Console.WriteLine("Im Browser öffnen: " + u);
                Console.WriteLine("Beenden mit Strg+C.");
                Console.WriteLine();
                // --browser: Seite gleich im Standardbrowser öffnen (für den lokalen Start)
                if (args.Contains("--browser") && app.Urls.Count > 0)
                {
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(app.Urls.First()) { UseShellExecute = true }); }
                    catch (Exception ex) { Console.WriteLine("Browser konnte nicht geöffnet werden: " + ex.Message); }
                }
            });
            app.Run();
        }

        /// <summary>
        /// Datendatei: --daten "&lt;pfad&gt;" bzw. PLANIST_DATEN, sonst daten/ im Programmordner
        /// (beim ersten Start mit den Beispieldaten gefüllt).
        /// </summary>
        private static string ResolveDataPath(IConfiguration cfg, string contentRoot)
        {
            var p = cfg["daten"] ?? cfg["PLANIST_DATEN"];
            if (!string.IsNullOrWhiteSpace(p)) return Path.GetFullPath(Environment.ExpandEnvironmentVariables(p.Trim().Trim('"')));
            var path = Path.Combine(contentRoot, "daten", "Kostenstellen PlanIst-daten.txt");
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var sample = Path.Combine(AppContext.BaseDirectory, "beispiel", "Kostenstellen PlanIst-daten.txt");
                if (File.Exists(sample)) File.Copy(sample, path);
            }
            return path;
        }

        private static bool BasicAuthOk(HttpContext ctx, string user, string pass)
        {
            var h = ctx.Request.Headers.Authorization.ToString();
            if (!h.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                var raw = Encoding.UTF8.GetString(Convert.FromBase64String(h.Substring(6).Trim()));
                int i = raw.IndexOf(':');
                if (i < 0) return false;
                var a = Encoding.UTF8.GetBytes(raw.Substring(0, i) + "\n" + raw.Substring(i + 1));
                var b = Encoding.UTF8.GetBytes(user + "\n" + pass);
                return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(a, b);
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// Hält die Datendatei im Speicher. Alle Zugriffe laufen unter einer Sperre; ändert ein anderes
    /// Programm (z. B. die Desktop-App) die Datei, wird sie vor dem nächsten Zugriff neu gelesen.
    /// </summary>
    public sealed class Store
    {
        private readonly object gate = new object();
        private DataStore ds;
        private DateTime stamp;
        public string FilePath { get; }

        public Store(string path)
        {
            FilePath = path;
            Reload();
        }

        private DateTime FileStamp() => File.Exists(FilePath) ? File.GetLastWriteTimeUtc(FilePath) : DateTime.MinValue;

        private void Reload()
        {
            ds = DataStore.Load(FilePath);
            ds.Changed += () => stamp = FileStamp();
            stamp = FileStamp();
        }

        public T Use<T>(Func<DataStore, T> f)
        {
            lock (gate)
            {
                if (FileStamp() != stamp) Reload();
                return f(ds);
            }
        }
    }

    public sealed class ApiError : Exception
    {
        public ApiError(string message) : base(message) { }
    }

    // ------------------------------------------------------------ Anfragen

    public sealed class CostCenterBody { public string Nr { get; set; } public string Name { get; set; } public string Group { get; set; } }
    public sealed class GroupBody { public string Name { get; set; } public int Delta { get; set; } }
    public sealed class ValueChange { public string Nr { get; set; } public int Year { get; set; } public int Month { get; set; } public string Field { get; set; } public double? Value { get; set; } }
    public sealed class ValuesBody { public List<ValueChange> Changes { get; set; } }
    public sealed class CommentBody { public string Object { get; set; } public int Year { get; set; } public int Month { get; set; } public string Text { get; set; } public double? Dx { get; set; } public double? Dy { get; set; } }
    public sealed class ImportApplyBody { public string Token { get; set; } public bool CreateUnknown { get; set; } }

    public static class Api
    {
        private sealed class PendingImport { public ImportResult Result; public DateTime Created; public string FileName; }
        private static readonly ConcurrentDictionary<string, PendingImport> pending = new ConcurrentDictionary<string, PendingImport>();

        public static object Snapshot(DataStore ds, string message = null) => new
        {
            file = ds.FilePath,
            saveError = ds.LastSaveError,
            message,
            groups = ds.Groups,
            costCenters = ds.CostCenters.Select(k => new { nr = k.Nr, name = k.Name ?? "", group = k.Group ?? "" }),
            values = ds.Values.Select(kv => new object[] { kv.Key.nr, kv.Key.year, kv.Key.month, kv.Value.Plan, kv.Value.Ist }),
            comments = ds.Comments.Select(c => new { @object = c.Object, year = c.Year, month = c.Month, text = c.Text, dx = Math.Round(c.Dx, 1), dy = Math.Round(c.Dy, 1) }),
        };

        private static IResult Run(Store store, Func<DataStore, object> f)
        {
            try { return Results.Json(store.Use(f)); }
            catch (ApiError e) { return Results.Json(new { error = e.Message }, statusCode: 400); }
        }

        private static string Clean(string s) => (s ?? "").Trim();

        private static void CheckName(string v, string what)
        {
            if (v == "") throw new ApiError($"Bitte {what} eingeben.");
            if (v.Contains('\t') || v.Contains('\n') || v.Contains('\r')) throw new ApiError("Tabulator und Zeilenumbruch sind nicht erlaubt.");
        }

        public static void Map(WebApplication app, Store store)
        {
            var api = app.MapGroup("/api");

            api.MapGet("/data", () => Run(store, ds => Snapshot(ds)));

            // ---------------------------------------------------- Kostenstellen

            api.MapPost("/costcenters", (CostCenterBody b) => Run(store, ds =>
            {
                var nr = Clean(b.Nr);
                CheckName(nr, "eine Nummer");
                if (ds.FindCostCenter(nr) != null) throw new ApiError($"Die Kostenstelle {nr} gibt es schon.");
                var grp = Clean(b.Group);
                if (grp != "") CheckName(grp, "eine Gruppe");
                ds.AddCostCenter(nr, Clean(b.Name).Replace("\t", " "), grp);
                return Snapshot(ds);
            }));

            api.MapPut("/costcenters/{nr}", (string nr, CostCenterBody b) => Run(store, ds =>
            {
                var k = ds.FindCostCenter(nr) ?? throw new ApiError($"Die Kostenstelle {nr} gibt es nicht.");
                var newNr = b.Nr == null ? k.Nr : Clean(b.Nr);
                CheckName(newNr, "eine Nummer");
                if (newNr != k.Nr && ds.FindCostCenter(newNr) != null) throw new ApiError($"Die Kostenstelle {newNr} gibt es schon.");
                var grp = b.Group == null ? k.Group : Clean(b.Group);
                if (grp != "") CheckName(grp, "eine Gruppe");
                ds.UpdateCostCenter(k, newNr, b.Name == null ? k.Name : Clean(b.Name).Replace("\t", " "), grp);
                return Snapshot(ds);
            }));

            api.MapDelete("/costcenters/{nr}", (string nr) => Run(store, ds =>
            {
                var k = ds.FindCostCenter(nr) ?? throw new ApiError($"Die Kostenstelle {nr} gibt es nicht.");
                ds.DeleteCostCenter(k);
                return Snapshot(ds);
            }));

            // ---------------------------------------------------- Gruppen

            api.MapPost("/groups", (GroupBody b) => Run(store, ds =>
            {
                var n = Clean(b.Name);
                CheckName(n, "einen Namen");
                if (ds.Groups.Contains(n)) throw new ApiError($"Die Gruppe „{n}“ gibt es schon.");
                ds.AddGroup(n);
                return Snapshot(ds);
            }));

            api.MapPut("/groups/{name}", (string name, GroupBody b) => Run(store, ds =>
            {
                if (!ds.Groups.Contains(name)) throw new ApiError($"Die Gruppe „{name}“ gibt es nicht.");
                var n = Clean(b.Name);
                CheckName(n, "einen Namen");
                if (n != name && ds.Groups.Contains(n)) throw new ApiError($"Die Gruppe „{n}“ gibt es schon.");
                if (n != name) ds.RenameGroup(name, n);
                return Snapshot(ds);
            }));

            api.MapPost("/groups/{name}/move", (string name, GroupBody b) => Run(store, ds =>
            {
                ds.MoveGroup(name, Math.Sign(b.Delta));
                return Snapshot(ds);
            }));

            api.MapDelete("/groups/{name}", (string name) => Run(store, ds =>
            {
                if (!ds.Groups.Contains(name)) throw new ApiError($"Die Gruppe „{name}“ gibt es nicht.");
                ds.DeleteGroup(name);
                return Snapshot(ds);
            }));

            // ---------------------------------------------------- Werte (Plan/Ist), als Sammeländerung

            api.MapPut("/values", (ValuesBody b) => Run(store, ds =>
            {
                var changes = b.Changes ?? new List<ValueChange>();
                foreach (var c in changes)
                {
                    if (ds.FindCostCenter(c.Nr ?? "") == null) throw new ApiError($"Die Kostenstelle {c.Nr} gibt es nicht.");
                    if (c.Month < 1 || c.Month > 12 || c.Year < 1900 || c.Year > 2200) throw new ApiError("Ungültiger Monat oder ungültiges Jahr.");
                    if (c.Field != "plan" && c.Field != "ist") throw new ApiError("Feld muss plan oder ist sein.");
                    if (c.Value.HasValue && (double.IsNaN(c.Value.Value) || double.IsInfinity(c.Value.Value))) throw new ApiError("Ungültige Zahl.");
                }
                ds.BeginBatch();
                try
                {
                    foreach (var c in changes)
                    {
                        double? v = c.Value.HasValue ? Math.Round(c.Value.Value, 2) : null;
                        if (c.Field == "plan") ds.SetPlan(c.Nr, c.Year, c.Month, v, false);
                        else ds.SetIst(c.Nr, c.Year, c.Month, v, false);
                    }
                    ds.Commit();
                }
                finally { ds.EndBatch(); }
                return Snapshot(ds);
            }));

            // ---------------------------------------------------- Kommentare

            api.MapPut("/comments", (CommentBody b) => Run(store, ds =>
            {
                var obj = Clean(b.Object);
                if (obj == "") throw new ApiError("Objekt fehlt.");
                if (b.Month < 0 || b.Month > 12) throw new ApiError("Ungültiger Monat.");
                if (b.Text != null) ds.SetComment(obj, b.Year, b.Month, b.Text.Replace("\r\n", "\n"));
                if (b.Dx.HasValue || b.Dy.HasValue)
                {
                    var c = ds.FindComment(obj, b.Year, b.Month);
                    if (c != null) ds.SetCommentOffset(c, (float)Math.Round(b.Dx ?? 0, 1), (float)Math.Round(b.Dy ?? 0, 1));
                }
                return Snapshot(ds);
            }));

            // ---------------------------------------------------- Import (Vorschau, dann übernehmen)

            api.MapPost("/import/preview", async (HttpRequest req) =>
            {
                if (!req.HasFormContentType) return Results.Json(new { error = "Bitte eine Datei hochladen." }, statusCode: 400);
                var form = await req.ReadFormAsync();
                var file = form.Files.FirstOrDefault();
                if (file == null || file.Length == 0) return Results.Json(new { error = "Bitte eine Datei hochladen." }, statusCode: 400);
                var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
                if (ext != ".xlsx" && ext != ".xlsm" && ext != ".csv" && ext != ".txt")
                    return Results.Json(new { error = $"Nicht unterstütztes Dateiformat: {ext} (erwartet .xlsx, .xlsm oder .csv)" }, statusCode: 400);
                var tmp = Path.Combine(Path.GetTempPath(), "planist-import-" + Guid.NewGuid().ToString("N") + ext);
                try
                {
                    await using (var fs = File.Create(tmp)) await file.CopyToAsync(fs);
                    return store.Use<IResult>(ds =>
                    {
                        ImportResult res;
                        try { res = Importer.Parse(tmp, ds); }
                        catch (Exception ex)
                        {
                            return Results.Json(new { error = Path.GetFileName(file.FileName) + ": " + ex.Message + " Erwartet werden die Spalten A Kostenstelle, B Monat, C Jahr, D Wert." }, statusCode: 400);
                        }
                        res.Source = Path.GetFileName(file.FileName);
                        foreach (var old in pending.Where(p => p.Value.Created < DateTime.UtcNow.AddMinutes(-30)).ToList()) pending.TryRemove(old.Key, out _);
                        var token = Guid.NewGuid().ToString("N");
                        pending[token] = new PendingImport { Result = res, Created = DateTime.UtcNow, FileName = res.Source };
                        var rowsByLine = res.Rows.ToDictionary(r => r.Line);
                        return Results.Json(new
                        {
                            token,
                            fileName = res.Source,
                            headerSkipped = res.HeaderSkipped,
                            rowCount = res.Rows.Count,
                            mergedRows = res.MergedRows,
                            mergedGroups = res.MergedGroups,
                            unknown = res.UnknownNrs.ToList(),
                            values = res.Groups.Select(g =>
                            {
                                var k = ds.FindCostCenter(g.Nr);
                                var old = k == null ? null : ds.Get(g.Nr, g.Year, g.Month).Ist;
                                return new { nr = g.Nr, display = k?.Display ?? g.Nr, known = k != null, year = g.Year, month = g.Month, sum = g.Sum, lines = g.Lines.Count, oldIst = old };
                            }),
                            merged = res.Groups.Where(g => g.Merged).SelectMany(g => g.Lines.Select(l => new { line = l, nr = g.Nr, year = g.Year, month = g.Month, value = rowsByLine[l].Value, sum = g.Sum })),
                            errors = res.Errors.Select(e => new { line = e.Line, message = e.Message }),
                            unknownLines = res.Groups.Where(g => ds.FindCostCenter(g.Nr) == null).Sum(g => g.Lines.Count),
                        });
                    });
                }
                finally { try { File.Delete(tmp); } catch { } }
            }).DisableAntiforgery();

            api.MapPost("/import/apply", (ImportApplyBody b) => Run(store, ds =>
            {
                if (b.Token == null || !pending.TryRemove(b.Token, out var p)) throw new ApiError("Die Importvorschau ist abgelaufen. Bitte die Datei erneut wählen.");
                var ar = Importer.Apply(ds, p.Result, b.CreateUnknown);
                var res = p.Result;
                var msg = $"{ar.Written} Ist-Werte übernommen" + (ar.Overwritten > 0 ? $" ({ar.Overwritten} ersetzt)" : "") + "." +
                          (ar.Created > 0 ? $"\n{ar.Created} Kostenstelle{(ar.Created == 1 ? "" : "n")} neu angelegt." : "") +
                          (ar.SkippedUnknown > 0 ? $"\n{ar.SkippedUnknown} Zeilen mit unbekannter Kostenstelle übersprungen." : "") +
                          (res.Errors.Count > 0 ? $"\n{res.Errors.Count} fehlerhafte Zeilen übersprungen." : "");
                return new { data = Snapshot(ds), message = msg, report = Importer.Report(res, ar, b.CreateUnknown) };
            }));

            // ---------------------------------------------------- Export

            api.MapGet("/export", () =>
            {
                var tmp = Path.Combine(Path.GetTempPath(), "planist-export-" + Guid.NewGuid().ToString("N") + ".xlsx");
                try
                {
                    store.Use(ds => Exporter.Export(ds, tmp));
                    var bytes = File.ReadAllBytes(tmp);
                    return Results.File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                        "Kostenstellen PlanIst " + DateTime.Today.ToString("yyyy-MM-dd") + ".xlsx");
                }
                finally { try { File.Delete(tmp); } catch { } }
            });
        }
    }
}
