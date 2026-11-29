using System.Text.Json;
using DownKyi.Core.Settings;
using DownKyi.Presentation;
using DownKyi.Services.Video;
using DownKyi.Services.Watch;
using DownKyi.ViewModels;

namespace DownKyi.Desktop.Tests;

public sealed class WatchPlaylistTests
{
    [Fact]
    public void ExplicitPartIsKeptWhileAnUnqualifiedVideoOffersBothParts()
    {
        const string bvid = "BV1xx411c7mD";
        const string url = "https://www.bilibili.com/video/" + bvid;
        var detail = new VideoDetailParseResult(null,
        [
            new VideoSection
            {
                VideoPages =
                [
                    new VideoPage { Bvid = bvid, Avid = 55, Cid = 301, Page = 1, Name = "第一段" },
                    new VideoPage { Bvid = bvid, Avid = 55, Cid = 302, Page = 2, Name = "第二段", MetadataDurationSeconds = 125 }
                ]
            }
        ]);

        var items = WatchWindowViewModel.PlaylistChoicesFor(detail, url);
        Assert.Equal(2, items.Count);
        Assert.False(WatchPlaylistEntry.SameIdentity(items[0].Media, items[1].Media));
        var selected = Assert.Single(WatchWindowViewModel.PlaylistChoicesFor(detail, url + "?p=2"));
        Assert.Equal(302L, selected.Media.Cid);
        Assert.Equal("02:05", selected.DurationLabel);
        Assert.Equal(selected, WatchPlaylistEntry.FromDraft(selected.ToDraft()));
    }

    [Fact]
    public void CloudPlaylistFieldsAreReadWithoutRequiringThemOnAnOldSnapshot()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var snapshot = JsonSerializer.Deserialize<WatchRoomSnapshot>("""
            {
              "version":8, "mediaRevision":3, "media":{"episodeId":8},
              "playlist":{"revision":5,"autoplay":true,"finished":false,
                "current":{"media":{"episodeId":8},"title":"第一集"},
                "items":[{"media":{"episodeId":9},"title":"第二集","durationSeconds":150}]}
            }
            """, options);
        Assert.NotNull(snapshot);
        Assert.Equal(3L, snapshot.MediaRevision);
        Assert.NotNull(snapshot.Playlist);
        Assert.Equal(5L, snapshot.Playlist.Revision);
        Assert.Equal(9L, Assert.Single(snapshot.Playlist.Items).Media.EpisodeId);
        Assert.Null(JsonSerializer.Deserialize<WatchRoomSnapshot>("""{"version":2}""", options)?.Playlist);
    }

    [Fact]
    public async Task HomeDraftSurvivesSettingsReloadInTheSameOrder()
    {
        var directory = Directory.CreateTempSubdirectory("bilicinema-playlist-");
        try
        {
            var path = Path.Combine(directory.FullName, "settings.json");
            using (var settings = new SettingsStore(path))
            {
                Assert.Empty(settings.Current.WatchPlaylistDraft);
                settings.Update(current => current with
                {
                    WatchPlaylistDraft = [new WatchPlaylistDraftItem(10, 0, null, 0, "电影", 600, null),
                        new WatchPlaylistDraftItem(7, 0, null, 0, "下一部", 900, null)]
                });
                await settings.FlushAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            }

            using var reopened = new SettingsStore(path);
            Assert.Equal([10L, 7L], reopened.Current.WatchPlaylistDraft.Select(item => item.EpisodeId));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
