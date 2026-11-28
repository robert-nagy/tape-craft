using TapeCraft.Domain;

namespace TapeCraft.UnitTests.Domain;

public sealed class PagedReadTests
{
    private readonly List<int> _asked = [];
    private readonly List<(string Items, int Next)> _stored = [];

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private Task Read(int start, int total, params string[][] pages)
    {
        var queue = new Queue<string[]>(pages);
        return PagedRead.FromAsync<string>(
            start,
            (offset, _) =>
            {
                _asked.Add(offset);
                return Task.FromResult(new SpotifyPage<string>(queue.Dequeue(), total));
            },
            (items, next, _) =>
            {
                _stored.Add((string.Join(",", items), next));
                return Task.CompletedTask;
            },
            Cancel);
    }

    [Fact]
    public async Task Stores_each_page_with_the_offset_to_continue_from()
    {
        await Read(0, 3, ["a", "b"], ["c"]);

        Assert.Equal([0, 2], _asked);
        Assert.Equal([("a,b", 2), ("c", 3)], _stored);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3, 3)]
    [InlineData(5, 3)] // The collection shrank since the offset was saved.
    public async Task Stores_nothing_when_nothing_is_left(int start, int total)
    {
        await Read(start, total, Array.Empty<string>());

        Assert.Equal([start], _asked);
        Assert.Empty(_stored);
    }

    [Fact]
    public async Task Refuses_to_call_a_read_complete_that_stops_early()
    {
        var error = await Assert.ThrowsAsync<SpotifyException>(() => Read(0, 3, ["a"], []));

        Assert.Equal("Spotify returned an empty page at 1 of 3", error.Message);
        Assert.Equal([("a", 1)], _stored);
    }

    [Fact]
    public async Task Refuses_a_page_without_items() =>
        await Assert.ThrowsAsync<SpotifyException>(() => PagedRead.FromAsync<string>(
            0, (_, _) => Task.FromResult(new SpotifyPage<string>(null!, 3)), (_, _, _) => Task.CompletedTask, Cancel));

    [Fact]
    public async Task Reads_no_further_when_a_page_cannot_be_stored()
    {
        var asked = 0;
        await Assert.ThrowsAsync<IOException>(() => PagedRead.FromAsync<string>(
            0,
            (_, _) =>
            {
                asked++;
                return Task.FromResult(new SpotifyPage<string>(["a"], 3));
            },
            (_, _, _) => throw new IOException("disk full"),
            Cancel));

        Assert.Equal(1, asked);
    }

    [Fact]
    public async Task Refuses_a_negative_offset() =>
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Read(-1, 3, []));

    [Fact]
    public async Task Stops_when_the_caller_gives_up()
    {
        using var caller = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PagedRead.FromAsync<string>(
            0,
            (_, _) => Task.FromResult(new SpotifyPage<string>(["a"], 3)),
            (_, _, _) => caller.CancelAsync(),
            caller.Token));
    }
}
