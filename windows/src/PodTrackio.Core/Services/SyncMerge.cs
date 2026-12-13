using System.Text.Json;
using PodTrackio.Core.Models;

namespace PodTrackio.Core.Services;

/// <summary>The merge rules of AppViewModel.syncWithSupabase, ported one to one.</summary>
public static class SyncMerge
{
    public static List<Podcast> Podcasts(List<Podcast> local, List<Podcast> remote)
    {
        var values = local.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.Last());
        foreach (var r in remote)
            values[r.Id] = values.TryGetValue(r.Id, out var l) ? Podcast.MergedForSync(l, r) : r;
        return values.Values.OrderByDescending(p => p.DateAdded).ToList();
    }

    public static List<LearningCategory> Categories(List<LearningCategory> local, List<LearningCategory> remote)
    {
        var values = local.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.Last());
        foreach (var item in remote)
            if (item.UpdatedAt > (values.TryGetValue(item.Id, out var l) ? l.UpdatedAt : DateTimeOffset.MinValue)) values[item.Id] = item;
        return values.Values.OrderBy(c => c.SortOrder).ToList();
    }

    public static List<DailyLearningActivity> Activities(List<DailyLearningActivity> local, List<DailyLearningActivity> remote)
    {
        var values = local.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.Last());
        foreach (var item in remote)
        {
            if (!values.TryGetValue(item.Id, out var l)) { values[item.Id] = item; continue; }
            var m = l.Clone();
            m.WatchedSeconds = Math.Max(m.WatchedSeconds, item.WatchedSeconds);
            m.Sessions = Math.Max(m.Sessions, item.Sessions);
            m.GoalCompleted |= item.GoalCompleted;
            m.XpEarned = Math.Max(m.XpEarned, item.XpEarned);
            m.XpAwardedMinutes = Math.Max(m.XpAwardedMinutes, item.XpAwardedMinutes);
            m.CompletedPodcastIDs.UnionWith(item.CompletedPodcastIDs);
            m.DailyGoalXPAwarded |= item.DailyGoalXPAwarded;
            m.WeeklyGoalXPAwarded |= item.WeeklyGoalXPAwarded;
            values[item.Id] = m;
        }
        return values.Values.OrderBy(a => a.DateKey, StringComparer.Ordinal).ToList();
    }

    public static List<PodcastSummary> Summaries(List<PodcastSummary> local, List<PodcastSummary> remote)
    {
        var values = local.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.Last());
        foreach (var item in remote)
            if (item.GeneratedAt > (values.TryGetValue(item.Id, out var l) ? l.GeneratedAt : DateTimeOffset.MinValue)) values[item.Id] = item;
        return values.Values.ToList();
    }

    public static List<PodcastCollection> Collections(List<PodcastCollection> local, List<PodcastCollection> remote)
    {
        var values = local.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.Last());
        foreach (var item in remote) values[item.Id] = item;
        return values.Values.OrderBy(c => c.SortOrder).ToList();
    }

    /// Remote stats replace local, except totalXP and longestStreak keep the maximum.
    public static UserStats Stats(UserStats local, UserStats remote)
    {
        var merged = remote.Clone();
        merged.TotalXP = Math.Max(local.TotalXP, remote.TotalXP);
        merged.LongestStreak = Math.Max(local.LongestStreak, remote.LongestStreak);
        return merged;
    }
}

/// <summary>
/// SyncDiff: a local item differs from the server copy when their upload encodings differ
/// (whole-second dates, so a fractional local timestamp is not a change).
/// </summary>
public static class SyncDiff
{
    private static string F<T>(T value) => JsonSerializer.Serialize(value, Json.Fingerprint);
    public static bool Differs(Podcast local, Podcast? server) => server is null || F(PodcastDto.From(local, "")) != F(PodcastDto.From(server, ""));
    public static bool Differs(PodcastSummary local, PodcastSummary? server) => server is null || F(SummaryDto.From(local)) != F(SummaryDto.From(server));
    public static bool Differs(PodcastCollection local, PodcastCollection? server) => server is null || F(CollectionDto.From(local)) != F(CollectionDto.From(server));
}
