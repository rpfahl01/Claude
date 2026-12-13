using System.Collections.Generic;
using System.Linq;

namespace PlanIst.Model
{
    public enum SelKind { All, Group, Ungrouped, Cost }

    /// <summary>Auswahl: alle, eine Gruppe, ohne Gruppe oder eine Kostenstelle.</summary>
    public readonly struct Selection
    {
        public readonly SelKind Kind;
        public readonly string Key;
        public Selection(SelKind kind, string key = null) { Kind = kind; Key = key ?? ""; }

        public static readonly Selection All = new Selection(SelKind.All);
        public static readonly Selection Ungrouped = new Selection(SelKind.Ungrouped);
        public static Selection Group(string g) => new Selection(SelKind.Group, g);
        public static Selection Cost(string nr) => new Selection(SelKind.Cost, nr);

        /// <summary>Objektschlüssel wie in der Datendatei (CMT).</summary>
        public string Object => Kind switch
        {
            SelKind.All => "*",
            SelKind.Group => "G:" + Key,
            SelKind.Ungrouped => "U",
            _ => "K:" + Key,
        };

        public static Selection FromObject(string o)
        {
            if (string.IsNullOrEmpty(o) || o == "*") return All;
            if (o == "U") return Ungrouped;
            if (o.StartsWith("G:")) return Group(o.Substring(2));
            if (o.StartsWith("K:")) return Cost(o.Substring(2));
            return Cost(o);
        }

        public bool IsCost => Kind == SelKind.Cost;

        public IEnumerable<CostCenter> Members(DataStore ds)
        {
            string key = Key;
            return Kind switch
            {
                SelKind.All => ds.CostCenters,
                SelKind.Group => ds.CostCenters.Where(k => k.Group == key),
                SelKind.Ungrouped => ds.CostCenters.Where(k => string.IsNullOrEmpty(k.Group)),
                _ => ds.CostCenters.Where(k => k.Nr == key),
            };
        }

        public bool IsValid(DataStore ds) => Kind switch
        {
            SelKind.All => true,
            SelKind.Group => ds.Groups.Contains(Key),
            SelKind.Ungrouped => true,
            _ => ds.FindCostCenter(Key) != null,
        };

        public string Title(DataStore ds)
        {
            switch (Kind)
            {
                case SelKind.All: return "Alle Kostenstellen";
                case SelKind.Group: return "Gruppe " + Key;
                case SelKind.Ungrouped: return "Ohne Gruppe";
                default:
                    var k = ds.FindCostCenter(Key);
                    return k == null ? Key : (string.IsNullOrEmpty(k.Name) ? "Kostenstelle " + k.Nr : k.Nr + " " + k.Name);
            }
        }

        public bool Equals(Selection o) => Kind == o.Kind && Key == o.Key;
        public override bool Equals(object obj) => obj is Selection s && Equals(s);
        public override int GetHashCode() => (int)Kind * 397 ^ Key.GetHashCode();
        public static bool operator ==(Selection a, Selection b) => a.Equals(b);
        public static bool operator !=(Selection a, Selection b) => !a.Equals(b);
        public override string ToString() => Object;
    }
}
