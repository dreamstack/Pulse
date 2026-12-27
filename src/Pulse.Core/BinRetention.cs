using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pulse.Core;

public sealed record BinTotals(long Bytes,long Items);
public sealed record BinCheck(int Reviewed,int Removed,int Skipped,bool Complete);

public interface IRecycleBin
{
    Task<BinTotals?> ReadAsync();
    Outcome Open();
    Task<BinCheck> ExpireAsync(BinRetention rule,CancellationToken token);
}

// A separate opt-in for files that have already reached the user's bin.
// Never infer consent from the age filter used for temporary files.
public sealed record BinRetention([property:JsonRequired] int Days, [property:JsonRequired] DateTimeOffset EnabledUtc,
    [property:JsonRequired] bool IncludeExisting)
{
    public const int MaximumDays=3650;
    public bool Valid(DateTimeOffset now) => Days is >=1 and <=MaximumDays &&
        EnabledUtc >= DateTimeOffset.UnixEpoch && EnabledUtc <= now;
    public bool Eligible(DateTimeOffset? recycledUtc,DateTimeOffset now) =>
        Valid(now) && recycledUtc is { } time && time >= DateTimeOffset.UnixEpoch &&
        (IncludeExisting || time >= EnabledUtc) && now-time >= TimeSpan.FromDays(Days);
}

// A queued dashboard preference write must never restore an old retention choice.
public sealed class BinPreferences(Profile profile)
{
    private readonly string path=Path.Combine(Path.GetDirectoryName(profile.FileName)!,"bin-retention.json");

    public BinRetention? Read(DateTimeOffset now)
    {
        if(!File.Exists(path))return null;
        try
        {
            var rule=JsonSerializer.Deserialize<BinRetention>(File.ReadAllText(path));
            return rule?.Valid(now)==true ? rule : null;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){return null;}
    }

    public bool Write(BinRetention? rule,DateTimeOffset now)
    {
        if(rule!=null && !rule.Valid(now))return false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllText(temp,JsonSerializer.Serialize(rule));
            File.Move(temp,path,true);
            return true;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return false;}
    }
}
