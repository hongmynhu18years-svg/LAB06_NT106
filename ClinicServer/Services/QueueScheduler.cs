namespace ClinicServer.Services;

public sealed class QueueScheduler
{
    public QueueEntry? SelectNext(IReadOnlyList<QueueEntry> waitingItems, DateTime nowUtc)
    {
        if (waitingItems.Count == 0) return null;

        return waitingItems
            .Select(item =>
            {
                int waitMinutes = Math.Max(0, (int)(nowUtc - item.CreatedAt).TotalMinutes);
                int effectiveAging = item.AgingScore + waitMinutes;
                int effectiveScore = item.BaseWeight * 10 + effectiveAging;
                return (Item: item, Score: effectiveScore);
            })
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Item.CreatedAt)
            .First().Item;
    }
}
