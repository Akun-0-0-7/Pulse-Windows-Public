using System.Text.Json;
using System.Text.Json.Serialization;
namespace Pulse.Core;
public static class StorageJson
{
    public static JsonSerializerOptions Options { get; } = new() { PropertyNamingPolicy=JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive=true, WriteIndented=true, DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull };
}
public sealed class AppStorage(string root)
{
    public string Root { get; } = root;
    public AppConfig LoadConfig() => Load<AppConfig>("settings.json") ?? new();
    public List<UsageReading> LoadCache() => Load<List<UsageReading>>("usage-cache.json") ?? [];
    public void SaveConfig(AppConfig config) => Save("settings.json",config);
    public void SaveCache(List<UsageReading> readings) => Save("usage-cache.json",readings);
    public T? Load<T>(string name)
    {
        var path=Path.Combine(Root,Path.GetFileName(name));
        try
        {
            if(!File.Exists(path))return default;
            using var stream=File.OpenRead(path);
            Span<byte> prefix=stackalloc byte[4];var length=stream.ReadAtLeast(prefix,prefix.Length,false);
            var bom=prefix[..length];stream.Position=0;
            // Older files may have been written by tools that default to UTF-16/32.
            // Keep their BOM detection while the usual UTF-8 cache stays streamed.
            if(bom.StartsWith(new byte[]{0xff,0xfe})||bom.StartsWith(new byte[]{0xfe,0xff})||bom.StartsWith(new byte[]{0,0,0xfe,0xff}))
            {
                using var reader=new StreamReader(stream);
                return JsonSerializer.Deserialize<T>(reader.ReadToEnd(),StorageJson.Options);
            }
            if(bom.StartsWith(new byte[]{0xef,0xbb,0xbf}))stream.Position=3;
            return JsonSerializer.Deserialize<T>(stream,StorageJson.Options);
        }
        catch(JsonException) { return default; } catch(IOException) { return default; }
    }
    public void Save<T>(string name,T value)
    {
        Directory.CreateDirectory(Root);
        var path=Path.Combine(Root,Path.GetFileName(name)); var temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var stream=File.Create(temporary))JsonSerializer.Serialize(stream,value,StorageJson.Options);
            File.Move(temporary,path,true);
        }
        finally { if(File.Exists(temporary)) File.Delete(temporary); }
    }
}
