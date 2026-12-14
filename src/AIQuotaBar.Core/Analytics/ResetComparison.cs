namespace AIQuotaBar.Core.Analytics;

public enum ResetWindowRelation
{
    Earlier,
    SameInstant,
    Later,
    Elapsed,
    SelectedResetUnknown,
    Unreported
}

public sealed record ComparedReset(ResetAgendaItem Item, ResetWindowRelation Relation, TimeSpan? Difference = null);

public static class ResetComparison
{
    public static IReadOnlyList<ComparedReset> Create(ResetAgenda agenda, ResetAgendaItem selected)
    {
        return agenda.Upcoming.Where(IsSibling)
            .Select(item => selected.Window.ResetsAt is { } selectedReset ? Compare(item, selectedReset)
                : new ComparedReset(item, ResetWindowRelation.SelectedResetUnknown))
            .Concat(agenda.Unresolved.Where(IsSibling).Select(item => new ComparedReset(item,
                item.Window.ResetsAt is null ? ResetWindowRelation.Unreported : ResetWindowRelation.Elapsed)))
            .ToArray();

        bool IsSibling(ResetAgendaItem item) =>
            item.ProviderId == selected.ProviderId && item.Window.Id != selected.Window.Id;
    }

    private static ComparedReset Compare(ResetAgendaItem item, DateTimeOffset selectedReset)
    {
        var difference = item.Window.ResetsAt!.Value - selectedReset;
        if (difference == TimeSpan.Zero)
        {
            return new ComparedReset(item, ResetWindowRelation.SameInstant);
        }

        return new ComparedReset(item,
            difference > TimeSpan.Zero ? ResetWindowRelation.Later : ResetWindowRelation.Earlier,
            difference.Duration());
    }
}
