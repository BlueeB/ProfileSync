using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ProfileSync;

internal record Mark(string Session, bool Raid);
internal record Run(string Session, int Pid);
internal record Receipt(string Profile, string Hash, DateTimeOffset Time, string Action, string Peer,long FileTicks=0,Guid Raid=default,bool? HostRole=null);
internal record RaidStamp(Guid Raid);
internal record BackupPolicy(bool MajorOnly=true,int Days=0);
internal sealed class MenuTimer
{
    private double last=double.NaN;
    private bool returning;
    internal void InRaid()=>returning=true;
    internal bool Due(double now,int minutes){
        if(returning){returning=false;last=now;return true;}
        if(double.IsNaN(last))last=now;
        if(minutes<=0||now-last<minutes*60d)return false;
        last=now;return true;
    }
}
internal record Profile(string Id, string Username, string Name, long Account, int Level, long XP, string Scav);
internal enum Role { Host, Client }
internal class Store
{
    internal readonly object Registry=new();
    private readonly Dictionary<string,LinkedList<Turn>> lines=new();
    internal (int Active,int Waiting) Counts{
        get{lock(lines)return (lines.Count,lines.Values.Sum(q=>q.Count-1));}
    }
    // Entries are removed on success, error and cancellation. The oldest remaining
    // request is woken directly. Never hold a monitor across an await.
    internal sealed class Turn(Store store):IDisposable {
        private readonly System.Threading.Tasks.TaskCompletionSource ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
        private LinkedListNode<Turn>? node;
        private string profile="";
        internal Task Join(string id){
            lock(store.lines){
                if(node!=null)throw new InvalidOperationException("Request already queued.");
                profile=Id(id);
                if(!store.lines.TryGetValue(id,out var line))store.lines[id]=line=new();
                node=line.AddLast(this);
                if(line.First==node)ready.TrySetResult();
                return ready.Task;
            }
        }
        public void Dispose(){
            lock(store.lines){
                if(node?.List is not {} line)return;
                bool first=line.First==node;
                line.Remove(node);node=null;
                if(line.First==null)store.lines.Remove(profile);
                else if(first)line.First.Value.ready.TrySetResult();
            }
        }
    }
    internal const int Limit=12*1024*1024;
    internal readonly string Root, Data, Profiles;
    internal readonly Role Mode;
    internal Store(string root,Role mode)
    {
        Mode=mode;
        Root=Path.GetFullPath(root);
        Data=Path.Combine(Root,"user","ProfileSync");
        Profiles=Path.Combine(Root,"user","profiles");
        Directory.CreateDirectory(Data);
        Directory.CreateDirectory(Profiles);
        CheckPath(Data); CheckPath(Profiles);
    }
    static void CheckPath(string file)
    {
        if ((File.GetAttributes(file) & FileAttributes.ReparsePoint)!=0)
            throw new IOException("Profile links are not allowed.");
    }
    internal FileStream Lock() => new(Path.Combine(Data,"server.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    internal static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    internal static bool ValidId(string? id)=>id!=null && Regex.IsMatch(id,@"\A[0-9a-f]{24}\z");
    internal static string Id(string? id)=>ValidId(id)?id!:throw new InvalidDataException("Invalid profile ID");
    internal string FileOf(string id)=>Path.Combine(Profiles,Id(id)+".json");
    internal static void Atomic(string dest,byte[] content,bool fresh=false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        string tmp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var fs=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                fs.Write(content);fs.Flush(true);
            }
            File.Move(tmp,dest,!fresh);
        } finally {if(File.Exists(tmp))File.Delete(tmp);}
    }
    internal T? Read<T>(string name) where T:class
    {
        var path=Path.Combine(Data,name);
        if(!File.Exists(path))return null;
        CheckPath(path);
        return JsonSerializer.Deserialize<T>(File.ReadAllBytes(path))??throw new InvalidDataException("Corrupt state file");
    }
    internal void Write<T>(string name,T value)=>Atomic(Path.Combine(Data,name),JsonSerializer.SerializeToUtf8Bytes(value));
    internal void StartSession(int pid)=>Write("session.json",new Run(Guid.NewGuid().ToString("N"),pid));
    internal void Mark(string id,bool raid) => Write("seen/"+Id(id)+".json",new Mark(Read<Run>("session.json")!.Session,raid));
    internal IEnumerable<string> Seen()
    {
        var run=Read<Run>("session.json");
        if(run==null)yield break;
        foreach(var path in Directory.GetFiles(Profiles,"*.json")){
            string id=Path.GetFileNameWithoutExtension(path);
            if(!ValidId(id)||File.Exists(Path.Combine(Data,"private",id)))continue;
            var mark=Read<Mark>("seen/"+id+".json");
            if(mark?.Session==run.Session && !mark.Raid)yield return id;
        }
    }
    internal static Profile Parse(byte[] data,string id)
    {
        if(data.Length==0||data.Length>Limit)throw new InvalidDataException("Invalid profile size");
        using var doc=JsonDocument.Parse(data,new JsonDocumentOptions{AllowDuplicateProperties=false});
        var r=doc.RootElement;
        var info=r.GetProperty("info");
        if(info.GetProperty("wipe").GetBoolean())throw new InvalidDataException("Profile setup is incomplete.");
        var chars=r.GetProperty("characters");
        var pmc=chars.GetProperty("pmc");var scav=chars.GetProperty("scav");
        var avatar=pmc.GetProperty("Info");
        var user=info.GetProperty("username").GetString();
        var name=avatar.GetProperty("Nickname").GetString();
        var sid=Id(info.GetProperty("scavId").GetString());
        long aid=info.GetProperty("aid").GetInt64();
        if(Id(id)!=info.GetProperty("id").GetString()||id==sid||aid<=0||
            pmc.GetProperty("_id").GetString()!=id||pmc.GetProperty("savage").GetString()!=sid||
            pmc.GetProperty("aid").GetInt64()!=aid||scav.GetProperty("_id").GetString()!=sid||
            scav.GetProperty("aid").GetInt64()!=aid||info.GetProperty("wipe").GetBoolean()||
            string.IsNullOrWhiteSpace(user)||string.IsNullOrWhiteSpace(name)||user.Any(char.IsControl)||name.Any(char.IsControl)||
            user.StartsWith("headless_",StringComparison.OrdinalIgnoreCase)||
            pmc.GetProperty("Inventory").GetProperty("items").ValueKind!=JsonValueKind.Array||
            pmc.GetProperty("Quests").ValueKind!=JsonValueKind.Array||
            r.GetProperty("spt").ValueKind!=JsonValueKind.Object)
            throw new InvalidDataException("Incomplete, mismatched or headless profile.");
        if(r.TryGetProperty("inraid",out var raid)&&raid.ValueKind==JsonValueKind.Object&&
           raid.TryGetProperty("location",out var loc)&&loc.ValueKind!=JsonValueKind.Null && loc.GetString() is not (null or "" or "none"))
            throw new InvalidDataException("The character is still in a raid.");
        return new(id,user,name,aid,avatar.GetProperty("Level").GetInt32(),avatar.GetProperty("Experience").GetInt64(),sid);
    }
    // Atomic replacements of another profile can happen during a menu scan.
    // Read a stable file handle without denying Windows permission to rename it.
    static byte[] Snapshot(string path){
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        if(file.Length>Limit)throw new InvalidDataException("Profile exceeds the size limit");
        var data=new byte[(int)file.Length];
        file.ReadExactly(data);
        return data;
    }
    internal bool IsPrivate(string id)=>File.Exists(Path.Combine(Data,"private",Id(id)));
    // A single eligibility check for browser pairing, character lists and game transfers.
    // Malformed saves must not hide valid characters in the same folder.
    internal Profile? Character(string id){
        if(!ValidId(id)||IsPrivate(id))return null;
        try{
            var data=ReadSave(id);
            return data==null?null:Parse(data,id);
        }catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException or
            JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException or ArgumentException){
            return null;
        }
    }
    internal IEnumerable<Profile> Candidates(){
        foreach(var path in Directory.EnumerateFiles(Profiles,"*.json")){
            if(Character(Path.GetFileNameWithoutExtension(path)) is {} profile)yield return profile;
        }
    }
    private byte[]? ReadSave(string id)
    {
        string path=FileOf(id);
        if(!File.Exists(path))return null;
        CheckPath(path);
        if(new FileInfo(path).Length>Limit)throw new InvalidDataException("Profile exceeds the size limit");
        return Snapshot(path);
    }
    internal byte[]? Load(string id){
        var bytes=ReadSave(id);
        if(bytes!=null)Parse(bytes,id);
        return bytes;
    }
    internal void CheckUnique(Profile profile)
    {
        foreach(string other in Directory.GetFiles(Profiles,"*.json")){
            if(string.Equals(other,FileOf(profile.Id),StringComparison.OrdinalIgnoreCase))continue;
            using var doc=JsonDocument.Parse(Snapshot(other));
            var meta=doc.RootElement.GetProperty("info");
            foreach(string k in new[]{"id","scavId"})
                if(meta.GetProperty(k).GetString() is string key && (key==profile.Id||key==profile.Scav))
                    throw new InvalidDataException("Another profile already uses this ID.");
            if(meta.GetProperty("aid").GetInt64()==profile.Account||
               string.Equals(meta.GetProperty("username").GetString(),profile.Username,StringComparison.OrdinalIgnoreCase)||
               (doc.RootElement.TryGetProperty("characters",out var chars)&&chars.ValueKind==JsonValueKind.Object&&
               chars.TryGetProperty("pmc",out var pmc)&&pmc.ValueKind==JsonValueKind.Object&&pmc.TryGetProperty("Info",out var info)&&
               info.ValueKind==JsonValueKind.Object&&info.TryGetProperty("Nickname",out var nick)&&
               string.Equals(nick.GetString(),profile.Name,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Name or account already in use. Existing profile preserved.");
        }
    }
    internal void Archive(string id,byte[]? bytes,string kind="Backups")
    {
        if(bytes==null)return;
        var dest=Path.Combine(Data,kind,Id(id),Hash(bytes)+".json");
        if(!File.Exists(dest))Atomic(dest,bytes,true);
        if(!File.ReadAllBytes(dest).AsSpan().SequenceEqual(bytes))throw new IOException("Could not verify backup.");
    }
    internal volatile BackupPolicy Policy=new();
    internal Guid RaidOf(string id)=>Read<RaidStamp>("raids/"+Id(id)+".json")?.Raid??Guid.Empty;
    internal void ConfirmRaid(string id){
        Write("raids/"+Id(id)+".json",new RaidStamp(Guid.NewGuid()));
        Archive(id,Load(id)??throw new IOException("Missing end-of-raid save."));
    }

    // Only this profile's verified, content-addressed ProfileSync backups are eligible.
    // Keep at least one valid recovery file even if every backup is expired.
    internal int Prune(string id,DateTime utcNow){
        int days=Policy.Days;
        if(days is <1 or >3650)return 0;
        var parent=Path.Combine(Data,"Backups");
        var dir=Path.Combine(parent,Id(id));
        if(!Directory.Exists(dir))return 0;
        CheckPath(Data);CheckPath(parent);CheckPath(dir);
        var cutoff=utcNow.AddDays(-days);
        bool retained=false;
        int removed=0;
        foreach(var f in new DirectoryInfo(dir).EnumerateFiles("*.json",SearchOption.TopDirectoryOnly)
                    .OrderByDescending(f=>f.LastWriteTimeUtc)){
            if((f.Attributes&FileAttributes.ReparsePoint)!=0||f.Length>Limit||
                !Regex.IsMatch(f.Name,@"\A[A-F0-9]{64}\.json\z"))continue;
            if(retained&&f.LastWriteTimeUtc>=cutoff)continue;
            var bytes=File.ReadAllBytes(f.FullName);
            if(Hash(bytes)+".json"!=f.Name)continue;
            try{Parse(bytes,id);}
            catch(Exception e)when(e is InvalidDataException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException){continue;}
            if(!retained){retained=true;continue;}
            f.Refresh();
            if(!f.Exists||f.LastWriteTimeUtc>=cutoff||(f.Attributes&FileAttributes.ReparsePoint)!=0)continue;
            f.Delete();
            removed++;
        }
        return removed;
    }

    internal void Apply(string id,byte[]? expected,byte[] incoming,bool archive=true)
    {
        var profile=Parse(incoming,id);
        if(expected!=null){
            var original=Parse(expected,id);
            if(original.Account!=profile.Account||original.Scav!=profile.Scav)
                throw new InvalidDataException("Account or Scav ID mismatch.");
        }
        if(archive){Archive(id,expected);Archive(id,incoming);}
        // A new ID or renamed character may collide with a concurrent import.
        // Serialize only the short uniqueness check and the final rename.
        lock(Registry){
            CheckUnique(profile);
            if(!Same(Load(id),expected))throw new IOException("Save changed during sync.");
            if(!Same(expected,incoming))Atomic(FileOf(id),incoming,expected==null);
        }
        if(!Same(Load(id),incoming))throw new IOException("Verification failed after writing.");
    }
    internal static bool Same(byte[]? a,byte[]? b)=>a==null?b==null:b!=null&&a.AsSpan().SequenceEqual(b);
    internal (string Id,byte[] Data) BuildCopy(string source,string name,byte[] bytes)
    {
        if(Read<Mark>("seen/"+Id(source)+".json")?.Raid==true)
            throw new InvalidDataException("Raid exit not confirmed. Return to the main menu first.");
        if(!Regex.IsMatch(name,@"\A[A-Za-z0-9_]{3,15}\z"))throw new InvalidDataException("Use 3 to 15 letters, digits or underscores.");
        var origin=Parse(bytes,source);
        string NewId()=>DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString("x8")+Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        string id=NewId(),scav=NewId();
        int aid=RandomNumberGenerator.GetInt32(1000000,2000000);
        while(aid==origin.Account)aid=RandomNumberGenerator.GetInt32(1000000,2000000);
        using var buffer=new MemoryStream();
        using var doc=JsonDocument.Parse(bytes);
        using(var writer=new Utf8JsonWriter(buffer)){
            void Copy(JsonElement el,string path,string key)
            {
                if(el.ValueKind==JsonValueKind.Object){
                    writer.WriteStartObject();foreach(var prop in el.EnumerateObject()){
                        writer.WritePropertyName(prop.Name);Copy(prop.Value,path+"/"+prop.Name,prop.Name);
                    }writer.WriteEndObject();
                }else if(el.ValueKind==JsonValueKind.Array){
                    writer.WriteStartArray();foreach(var e in el.EnumerateArray())Copy(e,path+"/*","");writer.WriteEndArray();
                }else if(path is "/info/username" or "/characters/pmc/Info/Nickname" or "/characters/scav/Info/MainProfileNickname")
                    writer.WriteStringValue(name);
                else if(path=="/characters/pmc/Info/LowerNickname")writer.WriteStringValue(name.ToLowerInvariant());
                else if(el.ValueKind==JsonValueKind.String && el.GetString()==source)writer.WriteStringValue(id);
                else if(el.ValueKind==JsonValueKind.String && el.GetString()==origin.Scav)writer.WriteStringValue(scav);
                else if(key is "aid" or "KillerAccountId" or "accountId" && el.ToString()==origin.Account.ToString()){
                    if(el.ValueKind==JsonValueKind.Number)writer.WriteNumberValue(aid);else writer.WriteStringValue(aid.ToString());
                }else el.WriteTo(writer);
            }
            Copy(doc.RootElement,"","");
        }
        var copy=buffer.ToArray();CheckUnique(Parse(copy,id));
        return (id,copy);
    }
    internal string Clone(string source,string name)
    {
        var bytes=Load(source)??throw new InvalidDataException("No source profile.");
        var (id,copy)=BuildCopy(source,name,bytes);
        Archive(source,bytes);
        if(!Same(bytes,Load(source)))throw new IOException("The source changed while copying.");
        Atomic(Path.Combine(Data,"private",id),[],true);
        Atomic(FileOf(id),copy,true);
        return id;
    }
}
