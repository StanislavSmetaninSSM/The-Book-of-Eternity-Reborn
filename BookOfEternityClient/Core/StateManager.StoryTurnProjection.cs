using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BookOfEternityClient.Core;

public partial class StateManager
{
    // A fresh scan on the caller's existing lease. Only storage for this
    // file's decoded chunks and the longest row is reused, never turn data.
    private static async Task<int> ReadMaxTurnFromJsonLinesStoryAsync(StreamReader reader,LatestMortalStoryCapture? capture=null)
    {
        var block = ArrayPool<char>.Shared.Rent(32 * 1024);
        var pending = ArrayPool<char>.Shared.Rent(4096);
        var utf8 = ArrayPool<byte>.Shared.Rent(4096);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var used = 0;
        var maxTurn = 0;
        try
        {
            while (true)
            {
                var count = await reader.ReadAsync(block.AsMemory()).ConfigureAwait(false);
                if (count == 0) break;
                // A CRLF is two delimiters here. Its extra empty row has no
                // turn value, including when CR and LF straddle two chunks.
                ProcessStoryTurnBlock(block.AsSpan(0, count), keys, ref pending, ref used, ref utf8, ref maxTurn,capture);
            }

            if (used != 0)
                maxTurn = Math.Max(maxTurn, ProjectStoryTurn(pending.AsSpan(0, used), keys, ref utf8,capture));
            return maxTurn;
        }
        finally
        {
            ArrayPool<char>.Shared.Return(block, clearArray: true);
            ArrayPool<char>.Shared.Return(pending, clearArray: true);
            ArrayPool<byte>.Shared.Return(utf8, clearArray: true);
        }
    }

    private static void ProcessStoryTurnBlock(ReadOnlySpan<char> block, HashSet<string> keys,
        ref char[] pending, ref int used, ref byte[] utf8, ref int maxTurn,LatestMortalStoryCapture? capture)
    {
        while (!block.IsEmpty)
        {
            var delimiter = block.IndexOfAny('\r', '\n');
            if (delimiter == -1)
            {
                AppendStoryTurnChars(block, ref pending, ref used);
                return;
            }

            var fragment = block[..delimiter];
            if (used != 0)
            {
                AppendStoryTurnChars(fragment, ref pending, ref used);
                maxTurn = Math.Max(maxTurn, ProjectStoryTurn(pending.AsSpan(0, used), keys, ref utf8,capture));
                used = 0;
            }
            else
            {
                maxTurn = Math.Max(maxTurn, ProjectStoryTurn(fragment, keys, ref utf8,capture));
            }

            block = block[(delimiter + 1)..];
        }
    }

    private static void AppendStoryTurnChars(ReadOnlySpan<char> fragment, ref char[] pending, ref int used)
    {
        var needed = checked(used + fragment.Length);
        if (needed > pending.Length)
        {
            var grown = ArrayPool<char>.Shared.Rent(StoryTurnCapacity(pending.Length, needed));
            pending.AsSpan(0, used).CopyTo(grown);
            ArrayPool<char>.Shared.Return(pending, clearArray: true);
            pending = grown;
        }
        fragment.CopyTo(pending.AsSpan(used));
        used = needed;
    }

    private static int StoryTurnCapacity(int old, int needed) =>
        Math.Max(needed, (int)Math.Min(Array.MaxLength, 2L * old));

    private static int ProjectStoryTurn(ReadOnlySpan<char> row, HashSet<string> keys, ref byte[] utf8,LatestMortalStoryCapture? capture)
    {
        if (row.IsWhiteSpace()) return 0;
        var needed = Encoding.UTF8.GetByteCount(row);
        if (needed > utf8.Length)
        {
            var grown = ArrayPool<byte>.Shared.Rent(StoryTurnCapacity(utf8.Length, needed));
            ArrayPool<byte>.Shared.Return(utf8, clearArray: true);
            utf8 = grown;
        }

        var length = Encoding.UTF8.GetBytes(row, utf8);
        var bytes = utf8.AsMemory(0, length);
        using var document = JsonDocument.Parse(bytes);
        if (document.RootElement.ValueKind != JsonValueKind.Object) return 0;

        keys.Clear();
        int? turn = null;
        int? legacy = null;
        foreach (var property in document.RootElement.EnumerateObject())
        {
            var name = property.Name;
            // JsonObject materializes an ordinal key dictionary on lookup.
            // Preserve its behavior for repeated keys and unusual numbers.
            if (!keys.Add(name))
                return Observe(ProjectLegacyStoryTurn(bytes.Span));
            if (name is not ("turn" or "turnNumber") || property.Value.ValueKind != JsonValueKind.Number)
                continue;
            if (!property.Value.TryGetInt32(out var value))
                return Observe(ProjectLegacyStoryTurn(bytes.Span));
            if (name == "turn") turn = value;
            else legacy = value;
        }

        return Observe(turn ?? legacy ?? 0);

        int Observe(int value)
        {
            capture?.Observe(value,bytes.Span);
            return value;
        }
    }

    private sealed class LatestMortalStoryCapture : IDisposable
    {
        private byte[]? _row;
        private int _turn;
        private int _length;

        internal void Observe(int turn,ReadOnlySpan<byte> bytes)
        {
            if(turn<_turn)return;
            if(turn==_turn){_length=0;return;}
            _turn=turn;
            if(_row==null||_row.Length<bytes.Length)
            {
                if(_row!=null)ArrayPool<byte>.Shared.Return(_row,clearArray:true);
                _row=ArrayPool<byte>.Shared.Rent(bytes.Length);
            }
            bytes.CopyTo(_row);
            _length=bytes.Length;
        }

        internal JsonObject? ReadLatest()=>_length==0||_row==null?null:JsonNode.Parse(_row.AsSpan(0,_length)) as JsonObject;
        public void Dispose()
        {
            if(_row!=null)ArrayPool<byte>.Shared.Return(_row,clearArray:true);
            _row=null;
            _length=0;
        }
    }

    private static int ProjectLegacyStoryTurn(ReadOnlySpan<byte> row) =>
        JsonNode.Parse(row) is JsonObject obj ? GetJsonObjectInt(obj, "turn", "turnNumber") ?? 0 : 0;
}
