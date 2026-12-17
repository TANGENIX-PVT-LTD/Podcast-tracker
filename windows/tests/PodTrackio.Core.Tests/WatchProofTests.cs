using PodTrackio.Core.Models;
using Xunit;

namespace PodTrackio.Core.Tests;

public class WatchProofTests
{
    private static (WatchProof proof, WatchProofRecorder rec) Make(double duration = 100)
    {
        var proof = new WatchProof { YoutubeVideoId = "abcdefghijk" };
        proof.SetDuration(duration);
        var rec = new WatchProofRecorder();
        rec.Begin(0, 0);
        return (proof, rec);
    }

    [Fact]
    public void RealPlaybackMarksSlices()
    {
        var (proof, rec) = Make();
        for (var t = 1; t <= 50; t++) rec.Sample(proof, t, true, t, default);
        Assert.Equal(50, proof.RealSeconds);
        Assert.Equal(0, proof.SeekCount);
        Assert.InRange(proof.WatchedPercent, 50, 60);
    }

    [Fact]
    public void JumpToEndIsASkipNotWatching()
    {
        var (proof, rec) = Make();
        rec.Sample(proof, 1, true, 1, default);
        rec.Sample(proof, 98, true, 2, default);
        Assert.Equal(1, proof.SeekCount);
        Assert.Equal(97, proof.SkippedSeconds);
        Assert.True(proof.WatchedPercent <= 10);
    }

    [Fact]
    public void FastPlaybackBackgroundMuteAndIdleAreCounted()
    {
        var (proof, rec) = Make();
        for (var t = 1; t <= 10; t++) rec.Sample(proof, t * 3, true, t, new WatchContext(true, true, true));
        Assert.Equal(10, proof.FastSeconds);
        Assert.Equal(3, proof.MaxRate);
        Assert.Equal(10, proof.BackgroundSeconds);
        Assert.Equal(10, proof.MutedSeconds);
        Assert.Equal(10, proof.IdleSeconds);
        Assert.Equal(0, proof.WatchedPercent);
    }
}
