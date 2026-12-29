using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Pulse.Core;
namespace Pulse.Tests;

public static class StorageMemoryTests
{
    [Check] public static void SavingManySmallRecordsDoesNotBufferTheWholeDocument()
    {
        WithStorage(store=>
        {
            var rows=Rows();store.Save("warm.json",rows.Take(1).ToList());
            var before=GC.GetAllocatedBytesForCurrentThread();
            store.Save("large.json",rows);
            var allocated=GC.GetAllocatedBytesForCurrentThread()-before;
            var length=new FileInfo(Path.Combine(store.Root,"large.json")).Length;
            Assert.True(length>2*1024*1024,"Allocation fixture must contain a multi-megabyte document of modest records.");
            Console.WriteLine($"Storage save: {length:N0} file bytes, {allocated:N0} allocated bytes.");
            Assert.True(allocated<512*1024,$"Saving modest records buffered the document: {allocated:N0} bytes allocated for {length:N0} file bytes.");
            var restored=store.Load<List<CacheRow>>("large.json")!;
            Assert.Equal(16000,restored.Count);Assert.Equal(rows[^1],restored[^1]);
        });
    }

    [Check] public static void LoadingManySmallRecordsAvoidsAWholeDocumentTextCopy()
    {
        WithStorage(store=>
        {
            var rows=Rows();store.Save("large.json",rows);store.Save("warm.json",rows.Take(1).ToList());
            _=store.Load<List<CacheRow>>("warm.json");
            var length=new FileInfo(Path.Combine(store.Root,"large.json")).Length;
            var before=GC.GetAllocatedBytesForCurrentThread();
            var restored=store.Load<List<CacheRow>>("large.json")!;
            var allocated=GC.GetAllocatedBytesForCurrentThread()-before;
            Console.WriteLine($"Storage load: {length:N0} file bytes, {allocated:N0} allocated bytes.");
            // The result graph necessarily allocates; a second UTF-16 copy of the
            // entire JSON document would alone exceed this budget.
            Assert.True(allocated<length*2,$"Loading retained avoidable whole-document buffers: {allocated:N0} bytes allocated for {length:N0} file bytes.");
            Assert.Equal(16000,restored.Count);Assert.Equal(rows[0],restored[0]);Assert.Equal(rows[^1],restored[^1]);
        });
    }

    [Check] public static void StorageRoundTripPreservesJsonShapeUnicodeAndNulls()
    {
        WithStorage(store=>
        {
            var row=new CacheRow(17,"缓存 🧪",123.45m,null);store.Save("row.json",row);
            Assert.Equal(row,store.Load<CacheRow>("row.json"));
            var bytes=File.ReadAllBytes(Path.Combine(store.Root,"row.json"));
            Assert.True(!bytes.AsSpan().StartsWith(new byte[]{0xef,0xbb,0xbf}),"Saved JSON unexpectedly gained a UTF-8 BOM.");
            using(var document=JsonDocument.Parse(bytes))
            {
                Assert.Equal(17,document.RootElement.GetProperty("index").GetInt32());
                Assert.Equal("缓存 🧪",document.RootElement.GetProperty("name").GetString());
                Assert.Equal(123.45m,document.RootElement.GetProperty("cost").GetDecimal());
                Assert.True(!document.RootElement.TryGetProperty("optional",out _),"Null properties should remain omitted.");
            }
            Assert.True(Encoding.UTF8.GetString(bytes).Contains("\n  \"index\"",StringComparison.Ordinal),"Saved JSON lost its existing indentation.");
            store.Save<CacheRow?>("row.json",null);Assert.Equal<CacheRow?>(null,store.Load<CacheRow>("row.json"));
            File.WriteAllText(Path.Combine(store.Root,"row.json"),"{\"INDEX\":18,\"NAME\":\"case\",\"COST\":2.5,\"OPTIONAL\":null}");
            Assert.Equal(new CacheRow(18,"case",2.5m,null),store.Load<CacheRow>("row.json"));
            Assert.Equal(0,Directory.GetFiles(store.Root,"*.tmp").Length);
        });
    }

    [Check] public static void LoadingPreservesExistingUnicodeBomEncodings()
    {
        WithStorage(store=>
        {
            const string json="{\"index\":17,\"name\":\"缓存 🧪\",\"cost\":123.45,\"optional\":null}";
            Encoding[] encodings=[new UTF8Encoding(false),new UTF8Encoding(true),Encoding.Unicode,Encoding.BigEndianUnicode,new UTF32Encoding(false,true),new UTF32Encoding(true,true)];
            foreach(var encoding in encodings)
            {
                File.WriteAllText(Path.Combine(store.Root,"row.json"),json,encoding);
                Assert.Equal(new CacheRow(17,"缓存 🧪",123.45m,null),store.Load<CacheRow>("row.json"));
            }
        });
    }

    [Check] public static void MissingMalformedAndUnreadableFilesStillReturnDefault()
    {
        WithStorage(store=>
        {
            Assert.Equal<CacheRow?>(null,store.Load<CacheRow>("missing.json"));
            Assert.Equal(0,store.Load<int>("missing.json"));
            var path=Path.Combine(store.Root,"row.json");
            foreach(var text in new[]{"","{","{\"index\":\"invalid\"}","null"})
            {File.WriteAllText(path,text);Assert.Equal<CacheRow?>(null,store.Load<CacheRow>("row.json"));}
            File.WriteAllText(path,"{}");
            using var locked=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            Assert.Equal<CacheRow?>(null,store.Load<CacheRow>("row.json"));
        });
    }

    [Check] public static void SerializationFailurePreservesOriginalAndRemovesTemporaryFile()
    {
        WithStorage(store=>
        {
            var path=Path.Combine(store.Root,"row.json");const string original="{\"original\":true}";File.WriteAllText(path,original);
            Assert.Throws<InvalidOperationException>(()=>store.Save("row.json",new FailingDocument { Records=Rows().Take(300).ToList() }));
            Assert.Equal(original,File.ReadAllText(path));
            Assert.Equal(0,Directory.GetFiles(store.Root,"*.tmp").Length);
        });
    }

    public sealed record CacheRow(int Index,string Name,decimal Cost,string? Optional)
    {
        public CacheRow():this(0,"",0,null) { }
    }
    public sealed class FailingDocument
    {
        public List<CacheRow> Records {get;init;}=[];
        [JsonPropertyOrder(1)] public string Failure=>throw new InvalidOperationException("Synthetic serialization failure.");
    }
    private static List<CacheRow> Rows()=>Enumerable.Range(0,16000).Select(i=>new CacheRow(i,"record-"+i.ToString("D5")+"-"+new string('x',96),12.5m,null)).ToList();
    private static void WithStorage(Action<AppStorage> run)
    {
        var root=Path.Combine(Path.GetTempPath(),"pulse-storage-memory-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try{run(new AppStorage(root));}finally{Directory.Delete(root,true);}
    }
}
