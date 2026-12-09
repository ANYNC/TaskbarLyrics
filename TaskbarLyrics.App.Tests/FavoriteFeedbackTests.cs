using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class FavoriteFeedbackTests
{
    [Fact]
    public void PreviewSurvivesOldIndexAndImmediatelyUnlocksOnConfirmation()
    {
        var now = DateTimeOffset.UnixEpoch;
        var feedback = new FavoriteFeedback();
        feedback.Observe(FavoriteStatus.NotLiked);

        Assert.True(feedback.TryBegin());
        Assert.True(feedback.IsSending);
        Assert.Equal(FavoriteStatus.Liked, feedback.Displayed);
        Assert.False(feedback.TryBegin());
        feedback.MarkSent(now);
        Assert.False(feedback.Observe(FavoriteStatus.NotLiked));
        Assert.False(feedback.TryBegin());
        Assert.Equal(FavoriteStatus.Liked, feedback.Displayed);
        Assert.True(feedback.Observe(FavoriteStatus.Liked));
        Assert.False(feedback.IsPending);
        Assert.True(feedback.TryBegin());
        Assert.Equal(FavoriteStatus.NotLiked, feedback.Displayed);
    }

    [Fact]
    public void WaitsForConfirmationAndRestoresTheLastKnownStatusOnTimeout()
    {
        var now = DateTimeOffset.UnixEpoch;
        var feedback = new FavoriteFeedback();
        feedback.Observe(FavoriteStatus.Liked);
        Assert.True(feedback.TryBegin());
        feedback.MarkSent(now);
        Assert.False(feedback.Observe(FavoriteStatus.Unknown));
        Assert.False(feedback.TryBegin());
        Assert.False(feedback.Expire(now.AddMilliseconds(2999)));
        Assert.True(feedback.Expire(now.AddSeconds(3)));
        Assert.Equal(FavoriteStatus.Liked, feedback.Displayed);
        Assert.False(feedback.IsPending);
        Assert.True(feedback.TryBegin());
    }

    [Fact]
    public void UnknownStatusPreviewsLikedAndWaitsForALikedResult()
    {
        var now = DateTimeOffset.UnixEpoch;
        var feedback = new FavoriteFeedback();
        Assert.True(feedback.TryBegin());
        Assert.Equal(FavoriteStatus.Liked, feedback.Displayed);
        Assert.False(feedback.Observe(FavoriteStatus.Liked));
        feedback.MarkSent(now);
        Assert.False(feedback.Observe(FavoriteStatus.NotLiked));
        Assert.False(feedback.TryBegin());
        Assert.Equal(FavoriteStatus.Liked, feedback.Displayed);
        Assert.True(feedback.Observe(FavoriteStatus.Liked));
        Assert.False(feedback.IsPending);

        feedback.Reset();
        Assert.Equal(FavoriteStatus.Unknown, feedback.Displayed);
    }
}
