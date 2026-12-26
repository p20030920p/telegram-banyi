using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Banyi;

internal enum Provider { Local, Flash, Pro }
internal enum Tone { Natural, Precise }

internal static class DataFile
{
    public static void Save<T>(string path,T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // No key in plaintext, message content or response body is serialized here.
        var tmp=path+".new";
        File.WriteAllBytes(tmp,JsonSerializer.SerializeToUtf8Bytes(value));
        File.Move(tmp,path,true);
    }
}

internal readonly record struct Tokens(long Hit,long Miss,long Output)
{
    public long Input => Hit+Miss;
    public long Total => Input+Output;
    public static Tokens Read(JsonElement usage)
    {
        static long? Count(JsonElement obj,string key) =>
            obj.ValueKind==JsonValueKind.Object && obj.TryGetProperty(key,out var p)
            && p.ValueKind==JsonValueKind.Number && p.TryGetInt64(out long v) && v>=0 && v<=100000000 ? v:null;
        long input=Count(usage,"prompt_tokens")??throw new InvalidDataException();
        long output=Count(usage,"completion_tokens")??throw new InvalidDataException();
        long? hit=Count(usage,"prompt_cache_hit_tokens");
        if (hit==null && usage.TryGetProperty("prompt_tokens_details",out var details))
            hit=Count(details,"cached_tokens");
        long? miss=Count(usage,"prompt_cache_miss_tokens");
        // When cache counters are unavailable, count all input at the higher rate.
        long known=hit??(miss.HasValue?input-miss.Value:0);
        if (known<0 || known>input || (miss.HasValue && miss.Value+known!=input)) known=0;
        return new Tokens(known,input-known,output);
    }
}

internal readonly record struct Rates(decimal Hit,decimal Miss,decimal Out)
{
    public decimal Cost(Tokens usage)=>(Hit*usage.Hit+Miss*usage.Miss+Out*usage.Output)/1_000_000m;
}

internal static class Pricing
{
    // CNY per million tokens, https://api-docs.deepseek.com/zh-cn/quick_start/pricing/ (2026-12-26).
    public static Rates Get(Provider provider,bool peak)
    {
        var off=provider switch {
            Provider.Flash => new Rates(.02m,1m,4m),
            Provider.Pro => new Rates(.15m,4.5m,13.5m),
            _ => new Rates(0,0,0)
        };
        return peak?new Rates(off.Hit*2,off.Miss*2,off.Out*2):off;
    }
    public static DateTimeOffset China(DateTimeOffset time)=>time.ToOffset(TimeSpan.FromHours(8));
    public static string Day(DateTimeOffset time)=>China(time).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    public static bool Peak(DateTimeOffset instant)
    {
        var t=China(instant);
        if (t.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) return false;
        int md=t.Month*100+t.Day;
        bool holiday=t.Year switch {
            2026 => md is (>=101 and <=103) or (>=215 and <=223) or (>=404 and <=406)
                or (>=501 and <=505) or (>=619 and <=621) or (>=925 and <=927) or (>=1001 and <=1007),
            2027 => md is (>=101 and <=103) or (>=205 and <=213) or (>=403 and <=405)
                or (>=501 and <=505) or 609 or 915 or (>=1001 and <=1007),
            _ => false
        };
        return !holiday && (t.Hour is >=9 and <12 or >=14 and <18);
    }
    public static string Money(decimal value,int places=6) =>
        value==0?"¥0.00":value<1m/(places>=6?1000000:10000)?(places>=6?"<¥0.000001":"<¥0.0001"):
        "¥"+value.ToString(places>=6?"0.00####":"0.00##",CultureInfo.InvariantCulture);
    public static string Name(Provider provider)=>provider switch {
        Provider.Flash=>"DeepSeek Flash",Provider.Pro=>"DeepSeek Pro",_=>"本机翻译"
    };
    public static string ApiId(Provider provider)=>provider switch {
        Provider.Flash=>"deepseek-flash",Provider.Pro=>"deepseek-v4-pro",_=>throw new ArgumentException()
    };
}

internal sealed class DayBill
{
    public decimal Cost {get;set;}
    public decimal Reserved {get;set;}
    public int Open {get;set;}
    public int Calls {get;set;}
    public long Hit {get;set;}
    public long Miss {get;set;}
    public long Output {get;set;}
    public decimal Last {get;set;}
    public long LastTokens {get;set;}
    public bool LastPeak {get;set;}
    public Provider LastProvider {get;set;}
    public bool Valid => Cost>=0 && Reserved>=0 && Open>=0 && Calls>=0 && Hit>=0 && Miss>=0 && Output>=0;
}

internal sealed class TranslationIssue(string message) : Exception(message);

/// <summary>
/// Updated on the WPF dispatcher. Persist the upper estimate BEFORE starting each HTTP operation.
/// This handles overlapping calls, app restarts, stale bubbles and requests without a usage response.
/// </summary>
internal sealed class CostBook
{
    internal sealed record Ticket(string Day,Provider Model,DateTimeOffset Sent,decimal Max)
    {
        public bool Closed {get;set;}
    }
    private readonly string path;
    private readonly Func<DateTimeOffset> clock;
    private readonly Dictionary<string,DayBill> days=new();
    public bool Unavailable {get;private set;}
    public decimal Session {get;private set;}
    public decimal Total=>days.Values.Sum(d=>d.Cost);
    public int UnknownCount=>Math.Max(0,days.Values.Sum(d=>d.Open)-InFlight);
    public int InFlight {get;private set;}
    public DateTimeOffset Now=>clock();
    public DayBill Today=>days.GetValueOrDefault(Pricing.Day(Now))??new DayBill();
    public event Action? Changed;
    public CostBook(string dir,Func<DateTimeOffset>? time=null)
    {
        clock=time??(()=>DateTimeOffset.UtcNow);
        path=Path.Combine(dir,"translation-usage.json");
        try
        {
            if (File.Exists(path))
            {
                var data=JsonSerializer.Deserialize<Dictionary<string,DayBill>>(File.ReadAllBytes(path));
                if (data==null || data.Values.Any(v=>v==null || !v.Valid)) throw new InvalidDataException();
                days=data;
            }
        }
        catch { Unavailable=true; }
    }
    private void Save()
    {
        try { DataFile.Save(path,days); }
        catch { Unavailable=true; }
        Changed?.Invoke();
    }
    public Ticket Reserve(Provider model,decimal limit,int promptBytes,int maxTokens)
    {
        if (Unavailable) throw new TranslationIssue("费用记录不可用，已暂停云端翻译");
        var now=Now;
        string date=Pricing.Day(now);
        var d=TodayOn(date);
        var maximum=Pricing.Get(model,true).Cost(new Tokens(0,promptBytes+128L,maxTokens));
        if (limit<=0 || d.Cost+d.Reserved+maximum>limit)
            throw new TranslationIssue("今日预算不足，请调整额度或切换本机翻译");
        d.Reserved+=maximum; d.Open++; InFlight++;
        Save();
        if (Unavailable) {
            d.Reserved-=maximum; d.Open--; InFlight--;
            throw new TranslationIssue("无法保存用量，已暂停云端翻译");
        }
        return new Ticket(date,model,now,maximum);
    }
    private DayBill TodayOn(string day)
    {
        if (!days.TryGetValue(day,out var bill)) days[day]=bill=new DayBill();
        return bill;
    }
    public void Complete(Ticket ticket,Tokens? usage,DateTimeOffset? created=null,bool unknown=false)
    {
        if (ticket.Closed) return;
        ticket.Closed=true; InFlight--;
        var held=days[ticket.Day];
        // For an interrupted call retain the budget reservation without inventing usage.
        if (!unknown) { held.Reserved-=ticket.Max; held.Open--; }
        if (usage is Tokens tokens)
        {
            var instant=created??ticket.Sent;
            var d=TodayOn(Pricing.Day(instant));
            d.LastPeak=Pricing.Peak(instant);
            d.LastProvider=ticket.Model;
            d.LastTokens=tokens.Total;
            d.Last=Pricing.Get(ticket.Model,d.LastPeak).Cost(tokens);
            d.Calls++; d.Cost+=d.Last; Session+=d.Last;
            d.Hit+=tokens.Hit; d.Miss+=tokens.Miss; d.Output+=tokens.Output;
        }
        Save();
    }
}
