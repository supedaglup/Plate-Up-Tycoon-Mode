using KitchenData;
using KitchenLib.References;
using System.Collections.Generic;

namespace PlateUpTycoon
{
    /// <summary>The appliances players can order from the Purchasing Desk, at Tycoon prices.</summary>
    public static class TycoonCatalogue
    {
        /// <summary>Fallback grouping from the game's shop tags, used only for appliances the menu layout does not mention.</summary>
        public enum Category { Cooking, Ingredients, Kitchen, DiningRoom, Decorations, Cleaning, Automation, Research, Footwear, Miscellaneous }

        public struct Entry
        {
            public int ApplianceID;
            public string Name;
            public int Cost;
            public Category Category;
            public bool IsUpgrade;
            public int ParcelItemID;
        }

        public const int PARCEL_CRATE_PRICE = 45;

        private static List<Entry> _all;
        private static List<Entry> _withoutUpgrades;

        private static List<Entry> _sold;
        private static List<Entry> _soldWithoutUpgrades;

        public static bool NeverSold(Entry e) => e.Category == Category.Research;

        public static IReadOnlyList<Entry> Entries
        {
            get
            {
                if (_all == null) Build();
                return TycoonUnlocks.UpgradesForSale ? _sold : _soldWithoutUpgrades;
            }
        }

        public static bool TryGet(int applianceID, out Entry entry)
        {
            foreach (Entry e in Entries)
            {
                if (e.ApplianceID == applianceID) { entry = e; return true; }
            }
            entry = default;
            return false;
        }

        public static bool TryGetAny(int applianceID, out Entry entry)
        {
            if (_all == null) Build();
            foreach (Entry e in _all)
            {
                if (e.ApplianceID == applianceID) { entry = e; return true; }
            }
            entry = default;
            return false;
        }

        public static List<Entry> InCategory(Category category)
        {
            var list = new List<Entry>();
            foreach (Entry e in Entries)
                if (e.Category == category) list.Add(e);
            return list;
        }

        private static void Build()
        {
            _all = new List<Entry>();
            foreach (Appliance appliance in GameData.Main.Get<Appliance>())
            {
                bool sellable = appliance.IsPurchasable && !appliance.PreventSale;
                bool upgrade = !sellable && (appliance.IsPurchasableAsUpgrade || appliance.IsAnUpgrade);
                if ((!sellable && !upgrade) || appliance.PurchaseCost <= 0)
                    continue;
                if (Mod.IsTycoonDesk(appliance.ID))
                    continue;
                string name = string.IsNullOrEmpty(appliance.Name) ? appliance.ID.ToString() : appliance.Name;
                Category category = Categorise(appliance);
                _all.Add(new Entry
                {
                    ApplianceID = appliance.ID,
                    Name = name,
                    Cost = TycoonPricing.Price(appliance, category, upgrade),
                    Category = category,
                    IsUpgrade = upgrade,
                });
            }
            AddParcelCrates();
            _all.Sort((a, b) => a.Cost != b.Cost ? a.Cost.CompareTo(b.Cost) : string.CompareOrdinal(a.Name, b.Name));
            _withoutUpgrades = _all.FindAll(e => !e.IsUpgrade);
            _sold = _all.FindAll(e => !NeverSold(e));
            _soldWithoutUpgrades = _withoutUpgrades.FindAll(e => !NeverSold(e));
            Mod.LogInfo($"Appliance catalogue: never sold (blueprint furniture): {string.Join(", ", _all.FindAll(NeverSold).ConvertAll(e => e.Name))}.");

            Mod.LogInfo($"Appliance catalogue built: {_withoutUpgrades.Count} shop appliances + {_all.Count - _withoutUpgrades.Count} upgrades.");
            TycoonPricing.WritePriceList(_all);
        }

        private static void AddParcelCrates()
        {
            var have = new HashSet<int>();
            foreach (Entry e in _all) have.Add(e.ApplianceID);
            int defaultProvider = GameData.Main.ReferableObjects.DefaultProvider != null ? GameData.Main.ReferableObjects.DefaultProvider.ID : 0;
            var added = new List<string>();
            foreach (Dish dish in GameData.Main.Get<Dish>())
            {
                if (dish?.MinimumIngredients == null) continue;
                foreach (Item item in dish.MinimumIngredients)
                {
                    if (item == null || !(item.DedicatedProvider is Appliance crate) || crate.ID == defaultProvider || have.Contains(crate.ID)) continue;
                    if (Mod.IsTycoonDesk(crate.ID)) continue;
                    if (StartingKit.Contains(crate.ID)) continue;
                    have.Add(crate.ID);
                    string name = Distinct(!string.IsNullOrEmpty(crate.Name) ? crate.Name : item.name, item, _all);
                    int cost = TycoonPricing.IsListed(crate) ? TycoonPricing.Price(crate, Category.Ingredients, false) : PARCEL_CRATE_PRICE;
                    _all.Add(new Entry { ApplianceID = crate.ID, Name = name, Cost = cost, Category = Category.Ingredients, ParcelItemID = item.ID });
                    added.Add($"{name} ({item.name})");
                }
            }
            Mod.LogInfo($"Appliance catalogue: ingredient crates sold as ingredient parcels: {(added.Count == 0 ? "none" : string.Join(", ", added))}.");
        }

        private static readonly HashSet<int> StartingKit = new HashSet<int>
        {
            KitchenLib.References.ApplianceReferences.PlateStackStarting, KitchenLib.References.ApplianceReferences.PlateStackWeakStarting,
            KitchenLib.References.ApplianceReferences.SinkStarting, KitchenLib.References.ApplianceReferences.SinkWeakStarting,
        };

        private static string Distinct(string name, Item item, List<Entry> all)
        {
            bool twin = false;
            foreach (Entry e in all) if (e.Name == name) { twin = true; break; }
            if (!twin) foreach (Dish dish in GameData.Main.Get<Dish>())
                {
                    if (dish?.MinimumIngredients == null) continue;
                    foreach (Item other in dish.MinimumIngredients)
                        if (other != null && other.ID != item.ID && other.DedicatedProvider is Appliance a && a.ID != item.DedicatedProvider.ID && a.Name == name) twin = true;
                }
            if (!twin) return name;
            string kind = item.name ?? "";
            int dash = kind.LastIndexOf(" - ", System.StringComparison.Ordinal);
            if (dash >= 0) kind = kind.Substring(dash + 3);
            if (kind.EndsWith(" Raw")) kind = kind.Substring(0, kind.Length - 4);
            kind = kind.Trim();
            return kind.Length == 0 || kind == name ? name : $"{name} ({kind})";
        }

        public static void Deliver(Unity.Entities.EntityManager em, UnityEngine.Vector3 position, int applianceID)
        {
            if (TryGetAny(applianceID, out Entry entry) && entry.ParcelItemID != 0)
                Kitchen.PostHelpers.CreateIngredientParcel(new Kitchen.EntityContext(em), position, entry.ParcelItemID);
            else
                Kitchen.PostHelpers.CreateApplianceParcel(em, position, applianceID);
        }

        private static HashSet<int> _ingredientSources;

        private static HashSet<int> IngredientSources
        {
            get
            {
                if (_ingredientSources != null) return _ingredientSources;
                _ingredientSources = new HashSet<int>();
                var referenced = new HashSet<int>();
                foreach (System.Reflection.PropertyInfo p in typeof(ApplianceReferences).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
                {
                    if (p.PropertyType != typeof(int)) continue;
                    int id = (int)p.GetValue(null);
                    referenced.Add(id);
                    if (p.Name.StartsWith("Source")) _ingredientSources.Add(id);
                }
                var added = new List<string>();
                foreach (Appliance a in GameData.Main.Get<Appliance>())
                    if (a != null && !referenced.Contains(a.ID) && TycoonMenuLayout.AssetKey(a.name).StartsWith("Source", System.StringComparison.OrdinalIgnoreCase) && _ingredientSources.Add(a.ID))
                        added.Add(a.name);
                if (added.Count > 0) Mod.LogInfo($"Appliance catalogue: ingredient sources known by their game name only: {string.Join(", ", added)}.");
                return _ingredientSources;
            }
        }

        public static Category Categorise(int applianceID)
        {
            if (!GameData.Main.TryGet<Appliance>(applianceID, out Appliance appliance)) return Category.Miscellaneous;
            return Categorise(appliance);
        }

        private static Category Categorise(Appliance appliance)
        {
            if (IngredientSources.Contains(appliance.ID))
                return Category.Ingredients;

            ShoppingTags tags = appliance.ShoppingTags;
            if ((tags & (ShoppingTags.Office | ShoppingTags.BlueprintStore | ShoppingTags.BlueprintUpgrader)) != 0) return Category.Research;
            if ((tags & ShoppingTags.Automation) != 0) return Category.Automation;
            if ((tags & ShoppingTags.Plumbing) != 0) return Category.Cleaning;
            if ((tags & ShoppingTags.Cooking) != 0) return Category.Cooking;
            if ((tags & ShoppingTags.FrontOfHouse) != 0) return Category.DiningRoom;
            if ((tags & ShoppingTags.Decoration) != 0) return Category.Decorations;
            if ((tags & (ShoppingTags.Basic | ShoppingTags.Technology)) != 0) return Category.Kitchen;
            return Category.Miscellaneous;
        }
    }
}
