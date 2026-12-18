using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace Mobius;

internal readonly record struct UsageRange(DateTime Start, DateTime End)
{
    internal static UsageRange For(string period, DateTime today) =>
        new(today.Date.AddDays(period switch { "30d" => -29, "7d" => -6, _ => 0 }), today.Date.AddDays(1));
    internal bool Contains(DateTime time) => time >= Start && time < End;
}

// Do not retain gateway objects. Their account, session and error fields can identify the user.
internal sealed record UsageEntry(DateTime Local, string Agent, string Model, string Provider,
    int Status, bool Failed, bool Canceled, bool HandedOn, long Input, long Output, long CacheRead,
    long CacheWrite, bool CacheUnknown, long First, decimal? Cost, string Currency, bool UsageUnknown = false)
{
    internal long Tokens => UsageUnknown ? 0 : Input + Output + (CacheUnknown ? 0 : CacheRead + CacheWrite);
    internal bool Complete => !UsageUnknown && !CacheUnknown;
    internal string TokenCell => UsageUnknown ? "未知" : CacheUnknown ? (Tokens == 0 ? "缓存未知" : $"小计 {Tokens:N0} · 缓存未知") : $"{Tokens:N0}";
    internal string Amount => Cost is decimal n ? UsageHistory.Money(n, Currency) : "未计价";
    internal bool Success => !HandedOn && !Failed && !Canceled && Status is >= 200 and < 400;
    internal bool Terminal => !HandedOn && (Success || Failed || Canceled);

    internal static UsageEntry? Parse(JsonElement row, UsageRange range, DateTimeOffset now, bool ledger = false)
    {
        string Field(string name) => row.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "";
        bool Flag(string name) => row.TryGetProperty(name, out var value) && value.GetBoolean();
        long Count(string name, bool required = false)
        {
            if (!required && !row.TryGetProperty(name, out _)) return 0;
            var value = row.GetProperty(name).GetInt64();
            return value is >= 0 and <= int.MaxValue ? value : throw new InvalidDataException();
        }
        var stamp = row.GetProperty("t").GetDateTimeOffset();
        var local = stamp.LocalDateTime;
        if (stamp > now || !range.Contains(local) || Flag("rejected") || Field("computer") != "" ||
            Field("source") is not ("" or "reported")) return null;
        var provider = Field("provider");
        var status = (int)Count("status");
        if (status >= 400 && provider == "") return null;
        string error = Field("err");
        bool canceled = Flag("canceled") || status == 499 &&
            (Field("err_type") == "agent_canceled" || error == "the agent canceled the request");
        decimal? price = null;
        // The ledger always emits a cost, including a placeholder zero for unknown prices.
        // JSONL omits cost unless the client actually reported a value (USD).
        if ((!ledger || Flag("priced")) && row.TryGetProperty("cost", out var amount) &&
            amount.ValueKind == JsonValueKind.Number && amount.TryGetDecimal(out decimal value) && value is >= 0 and < 1e16m)
            price = value;
        var currency = Field("currency");
        if (currency.Length == 0) currency = "USD";
        if (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper)) price = null;
        return new(local, Field("agent"), Field("model"), provider, status, status >= 400 || error != "", canceled,
            Flag("handed_on"), Count("in", true), Count("out", true), Count("cache_read"), Count("cache_write"),
            Flag("cache_unknown"), Count("ttft_ms"), price, price == null ? "" : currency, Flag("usage_unknown"));
    }
}

internal sealed record UsageHistory(UsageRange Range, DateTime AsOf, UsageEntry[] Rows, int Invalid)
{
    internal UsageHistory Slice(UsageRange range) => this with { Range = range, Rows = Rows.Where(r => range.Contains(r.Local)).ToArray() };
    internal int ActiveClients => Rows.Where(r => !r.HandedOn && r.Agent.Length > 0).Select(r => r.Agent).Distinct(StringComparer.OrdinalIgnoreCase).Count();
    internal static string Money(decimal n, string currency) =>
        (n is > 0 and < .000001m ? "<0.000001" : n.ToString("0.######")) + " " + currency;
    internal Dictionary<string, decimal> Costs => Rows.Where(r => r.Cost.HasValue).GroupBy(r => r.Currency)
        .ToDictionary(g => g.Key, g => g.Sum(r => r.Cost!.Value));
    internal int Unpriced => Rows.Count(r => r.Cost == null);
    internal string Estimate => Costs is {Count: > 0} totals
        ? string.Join("  /  ", totals.Select(p => Money(p.Value, p.Key))) : "未计价";
    internal bool CompleteTokens => Rows.Length>0 && Rows.All(r => r.Complete);
    internal bool HasSubtotal => !CompleteTokens && Tokens>0;
    internal string TokenSummary => CompleteTokens ? $"{Tokens:N0} Token" : HasSubtotal ? $"已知小计 {Tokens:N0} Token" : "Token 未知";
    internal string TokenGaps
    {
        get
        {
            int missing=Rows.Count(r=>r.UsageUnknown), cache=Rows.Count(r=>!r.UsageUnknown && r.CacheUnknown);
            return (missing>0 ? $"   ·   {missing} 次 Token 未知" : "") + (cache>0 ? $"   ·   {cache} 次缓存未知" : "");
        }
    }
    internal int Calls => Rows.Count(r => !r.HandedOn);
    internal long Tokens => Rows.Sum(r => r.Tokens);
    internal string SuccessRate
    {
        get
        {
            var completed = Rows.Count(r => r.Terminal);
            return completed > 0 ? $"{Rows.Count(r => r.Success)*100d/completed:0.#}%" : "无样本";
        }
    }
    internal string ReadShare => Tokens == 0 || Rows.Any(r => r.CacheUnknown || r.UsageUnknown) ? "无样本" : $"{Rows.Sum(r => r.CacheRead)*100d/Tokens:0.#}%";
    internal string FirstResponse => Rows.Where(r => r.Success && r.First > 0).Average(r => (double?)r.First) is double ms ? $"{ms:N0} ms" : "无样本";

    internal static async Task<UsageHistory> ReadLedger(HttpClient client, int port, UsageRange range, DateTimeOffset now, CancellationToken cancel)
    {
        var rows = new List<UsageEntry>();
        var pages = new HashSet<string>();
        int offset = 0, total = -1;
        var days = FormattableString.Invariant($"{range.Start:yyyy-MM-dd}..{range.End.AddDays(-1):yyyy-MM-dd}");
        do
        {
            var uri = $"http://127.0.0.1:{port}/v1/magpie/usage/requests?period={days}&computer=this&limit=500&offset={offset}";
            using var response = await client.GetAsync(uri, cancel).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false));
            var page = doc.RootElement;
            var entries = page.GetProperty("rows");
            var size = entries.GetArrayLength();
            int count = page.GetProperty("total").GetInt32();
            // Reject drifting totals and repeated pages. Never add the same page twice,
            // and never discard legitimate identical rows at different positions in one page.
            if (page.GetProperty("offset").GetInt32() != offset || total >= 0 && count != total ||
                size > 500 || count - (long)offset < size || size == 0 && count != offset ||
                !pages.Add(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(entries.GetRawText())))))
                throw new InvalidDataException();
            total = count;
            foreach (var item in entries.EnumerateArray())
            {
                cancel.ThrowIfCancellationRequested();
                if (UsageEntry.Parse(item, range, now, true) is {} row) rows.Add(row);
            }
            offset += size;
        } while (offset < total);
        return new(range, now.LocalDateTime, rows.OrderByDescending(r => r.Local).ToArray(), 0);
    }

    internal static UsageHistory ReadLocal(string file, UsageRange range, DateTimeOffset now, CancellationToken cancel)
    {
        var rows = new List<UsageEntry>();
        int invalid = 0;
        try
        {
            using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(input);
            var clears = UsageClears.Read();
            while (reader.ReadLine() is string line)
            {
                cancel.ThrowIfCancellationRequested();
                if (line.Length > 1024*1024) { invalid++; continue; }
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    if (UsageEntry.Parse(doc.RootElement, range, now) is {} row &&
                        !clears.Hides(row, doc.RootElement.GetProperty("t").GetDateTimeOffset())) rows.Add(row);
                }
                catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or InvalidDataException)
                { invalid++; }
            }
            if (clears.Revision != UsageClears.Read().Revision) throw new UsageClears.Unverified();
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        return new(range, now.LocalDateTime, rows.OrderByDescending(r => r.Local).ToArray(), invalid);
    }
}
