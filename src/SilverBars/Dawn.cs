using System;
using System.Linq.Expressions;
using System.Reflection;

namespace SilverBars
{
    /// <summary>DawnLib (soft): it replaces the game's save of the ship's items and skips any item it has no info for ("doesn't have a
    /// DawnItemInfo; cannot save"). Each bar is defined to it under a fixed key (silverbars:silver_bar_1000, ...), so its save keeps them.
    /// Nothing happens without DawnLib.</summary>
    internal static class Dawn
    {
        internal const string Guid = "com.github.teamxiaolan.dawnlib";
        // the bars' DawnLib keys (silverbars:silver_bar_<value>); saves made with DawnLib hold them, so they never change
        const string KeyNamespace = "silverbars", KeyPrefix = "silver_bar_";

        internal static void Register()
        {
            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(Guid)) return;
            try
            {
                // DawnLib is only reached by name, so the mod loads the same without it
                var lib = TypeFinder.Find("Dawn.DawnLib");
                var infoT = TypeFinder.Find("Dawn.DawnItemInfo");
                var builderT = TypeFinder.Find("Dawn.ItemInfoBuilder");
                var keyOpen = TypeFinder.Find("Dawn.NamespacedKey`1");
                if (lib == null || infoT == null || builderT == null || keyOpen == null) { Plugin.Log.LogWarning("DawnLib is here but not as expected: its save may skip the bars"); return; }
                var keyT = keyOpen.MakeGenericType(infoT);
                var from = keyT.GetMethod("From", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(string) }, null);
                var define = lib.GetMethod("DefineItem", BindingFlags.Public | BindingFlags.Static);
                if (from == null || define == null) { Plugin.Log.LogWarning("DawnLib is here but its DefineItem isn't as expected: its save may skip the bars"); return; }
                var nothing = Expression.Lambda(typeof(Action<>).MakeGenericType(builderT), Expression.Empty(), Expression.Parameter(builderT, "b")).Compile();
                foreach (var v in Bars.Values)
                    define.Invoke(null, new[] { from.Invoke(null, new object[] { KeyNamespace, KeyPrefix + v }), Bars.Items[v], nothing });
                Plugin.Log.LogInfo("The bars are known to DawnLib (silverbars:silver_bar_1 ... _10000): its save keeps them");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't register the bars with DawnLib; its save may skip them: {(e is TargetInvocationException t ? t.InnerException : e)}");
            }
        }
    }
}
