using System;
using System.Collections.Generic;

namespace KoePartResidency
{
    // An asset can be retained by an editor preview, several live vessels, or an eager consumer.
    // Releasing one owner never evicts an asset retained by another owner.
    internal sealed class PartAssetDemand
    {
        readonly Dictionary<object, HashSet<string>> assetsByOwner = new Dictionary<object, HashSet<string>>();
        readonly Dictionary<string, int> ownersByAsset = new Dictionary<string, int>(StringComparer.Ordinal);

        internal bool IsRetained(string asset)
        {
            return ownersByAsset.ContainsKey(asset);
        }

        internal void Update(object owner, IEnumerable<string> assets,
                             List<string> newlyRetained, List<string> released)
        {
            var next = new HashSet<string>(assets, StringComparer.Ordinal);
            assetsByOwner.TryGetValue(owner, out var previous);

            if (previous != null)
            {
                foreach (string asset in previous)
                {
                    if (next.Contains(asset))
                        continue;
                    int remaining = ownersByAsset[asset] - 1;
                    if (remaining == 0)
                    {
                        ownersByAsset.Remove(asset);
                        released.Add(asset);
                    }
                    else
                        ownersByAsset[asset] = remaining;
                }
            }

            foreach (string asset in next)
            {
                if (previous != null && previous.Contains(asset))
                    continue;
                ownersByAsset.TryGetValue(asset, out int existing);
                ownersByAsset[asset] = existing + 1;
                if (existing == 0)
                    newlyRetained.Add(asset);
            }

            if (next.Count == 0)
                assetsByOwner.Remove(owner);
            else
                assetsByOwner[owner] = next;
        }
    }
}
