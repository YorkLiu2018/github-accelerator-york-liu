using System.Net;
using GitHubAccelerator.Core.Models;

namespace GitHubAccelerator.Core.Probing;

public static class HostsUpdatePlanner
{
    public static IReadOnlyList<HostsEntry> Plan(
        IReadOnlyList<DomainSpec> domains,
        IReadOnlyList<DomainProbeOutcome> outcomes,
        IReadOnlyDictionary<string, IPAddress> currentEntries)
    {
        var byHost = outcomes.ToDictionary(outcome => outcome.Domain.Host, StringComparer.OrdinalIgnoreCase);
        var entries = new List<HostsEntry>();

        foreach (var domain in domains)
        {
            if (byHost.TryGetValue(domain.Host, out var outcome) && outcome.SelectedAddress is not null)
            {
                entries.Add(new HostsEntry(domain.Host, outcome.SelectedAddress));
            }
            else if (currentEntries.TryGetValue(domain.Host, out var current))
            {
                entries.Add(new HostsEntry(domain.Host, current));
            }
        }

        return entries;
    }
}
