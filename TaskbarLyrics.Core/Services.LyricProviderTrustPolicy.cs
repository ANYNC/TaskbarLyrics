using TaskbarLyrics.Core.Models;

namespace TaskbarLyrics.Core.Services;

public sealed class LyricProviderTrustPolicy
{
    public LyricProviderTrustPolicy(
        IEnumerable<LyricProviderId> trustOrder,
        IEnumerable<LyricProviderId> registeredProviders)
    {
        ArgumentNullException.ThrowIfNull(trustOrder);
        ArgumentNullException.ThrowIfNull(registeredProviders);

        var order = trustOrder.ToArray();
        var registered = registeredProviders.ToArray();
        var duplicate = order
            .GroupBy(provider => provider.Value, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new ArgumentException($"Trust order contains duplicate provider '{duplicate.Key}'.", nameof(trustOrder));
        }

        var registeredNames = registered
            .Select(provider => provider.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var orderNames = order
            .Select(provider => provider.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unknown = orderNames.Except(registeredNames, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        if (unknown is not null)
        {
            throw new ArgumentException($"Trust order contains unregistered provider '{unknown}'.", nameof(trustOrder));
        }

        var missing = registeredNames.Except(orderNames, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        if (missing is not null)
        {
            throw new ArgumentException($"Trust order omits registered provider '{missing}'.", nameof(trustOrder));
        }

        Order = order;
    }

    public IReadOnlyList<LyricProviderId> Order { get; }

    public static LyricProviderTrustPolicy CreateDefault(IEnumerable<LyricProviderId> registeredProviders)
    {
        ArgumentNullException.ThrowIfNull(registeredProviders);
        var registered = registeredProviders.ToArray();
        var hasQqV2 = registered.Any(provider =>
            string.Equals(provider.Value, KnownLyricProviders.QQMusicV2.Value, StringComparison.OrdinalIgnoreCase));
        var order = hasQqV2
            ? KnownLyricProviders.OnlineTrustOrder
            : KnownLyricProviders.OnlineTrustOrder.Where(provider => provider != KnownLyricProviders.QQMusicV2);
        return new LyricProviderTrustPolicy(order, registered);
    }
}
