using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ProfileSync;

internal record Pair(bool Host,string Id,string Pin,string Local,string Remote,int Port);
internal record Card(string Id,string Name,int Level);
internal record Menu(string Version, Card[] Profiles);
internal record Intent(string Version, string Id, bool Host, bool Automatic, bool DownloadOnly=false);
internal record Preference(Pair Binding,bool Enabled);
internal record ImportPrompt(string Phase,string Name,int Level,long XP,bool FromReview);
internal record Offer(string Version,string Id,bool Host,string Phase,string? Basis,string? Digest,string Name,int Level,long XP,bool Rollback,long FileTicks,Guid Raid=default);
internal record Review(Offer Host,Offer Client,bool OlderHost);
internal record Ack(string Step,string Digest);
internal enum Direction { Same, ToGuest, ToHost, Conflict }

internal sealed class ProfileInUse() : InvalidOperationException("This character is connected, in a raid or recently active. Close the game for this character and wait 10 seconds after confirmed logout or 60 seconds after unconfirmed activity. No profile was imported.");

internal sealed class LinkLost(IOException cause):IOException("Connection interrupted.",cause);

internal static partial class Transfer
{
    internal const string Version="PS63-C-SPT5.0.1";
    internal static bool Remembered(Store store,Pair p) =>
        store.Read<Preference>("auto.json") is {Enabled:true} choice && choice.Binding==p &&
        Peers.Known(store,p) && Last(store,p)!=null;
    internal static void Remember(Store store,Pair p,bool value)
    {
        if(!Peers.Known(store,p) || (value && Last(store,p)==null))
            throw new InvalidOperationException("Complete one verified sync before enabling AutoSync.");
        store.Write("auto.json",new Preference(p,value));
    }
    internal static Direction Compare(string? host,string? guest,string? hostBase,string? guestBase)
    {
        if(host==null)return guest!=null && hostBase==null && guestBase==null?Direction.ToHost:Direction.Conflict;
        if(host==guest)return Direction.Same;
        if(hostBase!=guestBase)return Direction.Conflict;
        if(hostBase==null)return guest==null?Direction.ToGuest:Direction.Conflict;
        if(guest==null)return Direction.Conflict;
        if(host==hostBase)return Direction.ToHost;
        if(guest==hostBase)return Direction.ToGuest;
        return Direction.Conflict;
    }
    internal static string Pin(X509Certificate certificate)=>certificate.GetCertHashString(HashAlgorithmName.SHA256);
    internal static X509Certificate2 Identity(Store store)
    {
        string path=Path.Combine(store.Data,"identity.pfx");
        if(!File.Exists(path)){
            if(Peers.Current(store)!=null||File.Exists(Path.Combine(store.Data,"pair.json"))||store.Read<ClientList>("clients.json")?.Clients.Length>0)throw new InvalidDataException("Local device key missing.");
            using var rsa=RSA.Create(3072);
            var request=new CertificateRequest("CN=ProfileSync",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature,true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection{new Oid("1.3.6.1.5.5.7.3.1"),new Oid("1.3.6.1.5.5.7.3.2")},false));
            using var cert=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddYears(2));
            Store.Atomic(path,cert.Export(X509ContentType.Pfx),true);
        }
        return X509CertificateLoader.LoadPkcs12FromFile(path,null,X509KeyStorageFlags.UserKeySet);
    }
    internal static async Task<T> Read<T>(Stream stream,CancellationToken cancel)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(135));
        try{return await ReadFrame<T>(stream,limit.Token);}
        catch(OperationCanceledException)when(!cancel.IsCancellationRequested){throw new TimeoutException("Peer stopped responding.");}
        catch(IOException e)when(e is not EndOfStreamException){cancel.ThrowIfCancellationRequested();throw new LinkLost(e);}
    }
    static async Task<T> ReadFrame<T>(Stream stream,CancellationToken cancel)
    {
        var prefix=new byte[4];await stream.ReadExactlyAsync(prefix,cancel);
        int size=BinaryPrimitives.ReadInt32BigEndian(prefix);
        if(size<1||size>17*1024*1024)throw new InvalidDataException("Invalid message length.");
        byte[] body=new byte[size];await stream.ReadExactlyAsync(body,cancel);
        return JsonSerializer.Deserialize<T>(body)??throw new InvalidDataException("Empty message.");
    }
    internal static async Task Write<T>(Stream s,T obj,CancellationToken cancel)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(obj);var prefix=new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(prefix,bytes.Length);
        try{await s.WriteAsync(prefix,cancel);await s.WriteAsync(bytes,cancel);await s.FlushAsync(cancel);}
        catch(IOException e)when(e is not EndOfStreamException){cancel.ThrowIfCancellationRequested();throw new LinkLost(e);}
    }
    internal static async Task<T> Exchange<T>(Stream stream,bool host,T value,CancellationToken cancel)
    {
        if(host)await Write(stream,value,cancel);
        T result=await Read<T>(stream,cancel);
        if(!host)await Write(stream,value,cancel);
        return result;
    }
    // SPT refreshes these timers even for an idle profile.
    // Normalize only the comparison copy. Backups and imports preserve every byte.
    internal static string Progress(byte[] bytes)
    {
        var tree=JsonNode.Parse(bytes)!;
        var pmc=tree["characters"]?["pmc"];
        bool normalized=false;
        void Clock(JsonNode? parent,string key){
            if(parent is JsonObject obj && obj[key]?.GetValueKind()==JsonValueKind.Number){
                obj[key]=0;
                normalized=true;
            }
        }
        Clock(pmc?["Health"],"UpdateTime");
        Clock(pmc?["Hideout"],"sptUpdateLastRunTimestamp");
        if(pmc?["battlePassDocumentLimitData"] is JsonObject timers)
            foreach(var entry in timers)Clock(entry.Value,"nextResetTime");
        return Store.Hash(normalized?JsonSerializer.SerializeToUtf8Bytes(tree):bytes);
    }
    internal static string ReceiptPath(Pair pair)=> (pair.Host?"state/clients/"+Peers.Key(pair)+"/":"state/")+Store.Id(pair.Id)+".json";
    internal static string ReceiptPath(Store store,Pair pair)=>
        !pair.Host && Peers.ClientFile(store)=="outbound.json"
            ? "state/outbound/"+Store.Id(pair.Id)+".json" : ReceiptPath(pair);
    internal static Receipt? Last(Store store,Pair pair)
    {
        if(pair.Id=="")return null;
        var state=store.Read<Receipt>(ReceiptPath(store,pair));
        if(state==null && pair.Host && store.Read<Pair>("pair.json") is {Host:true}){
            var legacy=store.Read<Receipt>("state/"+Store.Id(pair.Id)+".json");
            if(legacy?.Peer==pair.Pin)state=legacy;
        }
        if(state!=null && (state.Profile!=pair.Id||state.Peer!=pair.Pin))throw new InvalidDataException("Pairing differs from the last sync.");
        return state;
    }
    static bool PreviouslyVerified(Store store,Pair p,string digest){
        string dir=Path.Combine(store.Data,"history",Store.Id(p.Id));
        if(!Directory.Exists(dir))return false;
        foreach(var file in Directory.EnumerateFiles(dir,"*.json")){
            var rec=store.Read<Receipt>(file);
            if(rec?.Profile==p.Id&&rec.Peer==p.Pin&&rec.Hash==digest&&(rec.HostRole==null||rec.HostRole==p.Host))return true;
        }
        return false;
    }
    private static async Task Sync(Stream stream,Store store,Pair pair,string phase,Func<ImportPrompt,CancellationToken,Task<bool>> approve,CancellationToken cancel,Action? check,Func<byte[]?,byte[],Task>? apply,bool creating,long beforeSaveTicks,Func<Review,CancellationToken,Task<Direction>>? resolve,Action<string>? progress)
    {
        var id=Store.Id(pair.Id);
        if(File.Exists(Path.Combine(store.Data,"private",id)))throw new InvalidDataException("Private offline copy.");
        if(store.Read<Mark>("seen/"+id+".json")?.Raid==true)throw new InvalidDataException("Raid exit not confirmed. Return to the main menu on the original server first.");

        var local=store.Load(id);
        if(creating&&local!=null)throw new IOException("Profile already exists.");
        var last=Last(store,pair);
        var basis=last?.Hash;
        if(local==null && basis!=null)throw new InvalidDataException("Paired profile missing.");
        var meta=local==null?null:Store.Parse(local,id);
        var here=local==null?null:Progress(local);
        // Use each PC's own clock only as a veto, never to choose the winner.
        long fileTicks=local==null?0:beforeSaveTicks;
        bool rollback=here!=null&&last!=null&&here!=basis&&
            ((last.FileTicks>0&&fileTicks<last.FileTicks)||PreviouslyVerified(store,pair,here));
        var raid=pair.Host?store.RaidOf(id):last?.Raid??Guid.Empty;
        var offer=new Offer(Version,id,pair.Host,phase,basis,here,meta?.Name??"",meta?.Level??0,meta?.XP??0,rollback,fileTicks,raid);
        var remote=await Exchange(stream,pair.Host,offer,cancel);

        if(remote.FileTicks<0||remote.FileTicks>DateTime.MaxValue.Ticks||remote.Name==null||remote.Name.Length>128||remote.Name.Any(char.IsControl)||remote.Version!=Version||remote.Host==pair.Host||remote.Id!=id||remote.Phase!=phase||
           (remote.Digest!=null&&(remote.Digest.Length!=64||!remote.Digest.All(Uri.IsHexDigit))))
            throw new InvalidDataException("Device, profile or mode mismatch.");
        var there=remote.Digest;
        Direction dir=pair.Host?Compare(here,there,basis,remote.Basis):Compare(there,here,remote.Basis,basis);
        var source=pair.Host?offer:remote;
        var clientSave=pair.Host?remote:offer;
        bool olderHost=dir==Direction.ToGuest&&clientSave.Digest!=null&&
            (source.Rollback||source.Level<clientSave.Level||source.XP<clientSave.XP);
        bool olderClient=dir==Direction.ToHost&&source.Digest!=null&&
            (clientSave.Rollback||clientSave.Level<source.Level||clientSave.XP<source.XP);
        if(olderHost||olderClient)dir=Direction.Conflict;
        void Validate(byte[] data){
            var info=Store.Parse(data,id);
            if(meta!=null&&(info.Account!=meta.Account||info.Scav!=meta.Scav||info.Username!=meta.Username))
                throw new InvalidDataException("Account identity changed. Existing save preserved.");
            if(Progress(data)!=there||info.Name!=remote.Name||info.Level!=remote.Level||info.XP!=remote.XP)
                throw new InvalidDataException("The profile differs from the preview.");
        }
        void Stable(){
            check?.Invoke();
            if(!Store.Same(store.Load(id),local))throw new IOException("Profile changed. Review before retrying.");
        }
        Stable();
        bool fromReview=dir==Direction.Conflict;
        if(phase=="pull"&&dir==Direction.ToHost)throw new InvalidOperationException("Local changes detected. Compare at the next start.");
        if(fromReview){
            store.Archive(id,local,"Conflicts");
            if(local!=null&&there!=null){
                var other=await Exchange(stream,pair.Host,local,cancel);
                Validate(other);
                store.Archive(id,other,"Conflicts");
            }
            if(local==null||there==null)throw new InvalidDataException("Missing profile. Check backups before retrying.");
            if(phase!="once")throw new InvalidDataException("AutoSync stopped. Both versions are preserved. Compare saves before continuing.");
            Stable();
            if(pair.Host){
                var choice=await Read<Ack>(stream,cancel);
                if(choice==new Ack("use-host",here!))dir=Direction.ToGuest;
                else if(choice==new Ack("use-client",there))dir=Direction.ToHost;
            }else{
                if(resolve!=null)dir=await resolve(new Review(source,clientSave,olderHost),cancel);
                Stable();
                var choice=dir switch{
                    Direction.ToGuest=>new Ack("use-host",there),
                    Direction.ToHost=>new Ack("use-client",here!),
                    _=>new Ack("cancel",id)
                };
                await Write(stream,choice,cancel);
            }
            if(dir is not (Direction.ToGuest or Direction.ToHost))
                throw new InvalidOperationException("No version chosen. Both saves are unchanged.");
            Stable();
        }
        bool receive=dir==(pair.Host?Direction.ToHost:Direction.ToGuest);
        var hash=(receive?there:here)??throw new InvalidDataException("No valid profile.");
        if(phase=="pull"&&dir==Direction.Same&&basis==here&&remote.Basis==here&&source.Raid==clientSave.Raid){
            Stable();
            if(await Exchange(stream,pair.Host,new Ack("unchanged",hash),cancel)!=new Ack("unchanged",hash))
                throw new IOException("Missing snapshot confirmation.");
            return;
        }
        var target=local;
        if(dir!=Direction.Same){
            var permit=new Ack("import",hash);
            var decline=new Ack("decline",hash);
            if(receive){
                // Automatic writes require an unchanged host and a verified baseline
                // for this exact client and character. A conflict never qualifies.
                bool update=pair.Host&&!creating&&!fromReview&&meta!=null&&basis!=null&&
                    basis==here&&basis==remote.Basis&&Peers.Known(store,pair)&&!store.IsPrivate(id);
                bool ok;
                try{
                    ok=!pair.Host||update;
                    if(!ok){
                        using var decision=CancellationTokenSource.CreateLinkedTokenSource(cancel);
                        var answer=approve(new ImportPrompt(phase,remote.Name,remote.Level,remote.XP,fromReview),decision.Token);
                        try{
                            while(!answer.IsCompleted){
                                await Pulse(stream,new Ack("approval",hash),answer,cancel);
                            }
                            ok=await answer;
                        }finally{
                            decision.Cancel();
                            if(!answer.IsCompletedSuccessfully)try{await answer;}catch{}
                        }
                    }
                    if(ok)Stable();
                }catch(ProfileInUse){
                    await Write(stream,new Ack("active",hash),cancel);
                    throw;
                }
                await Write(stream,ok?permit:decline,cancel);
                if(!ok)throw new InvalidOperationException("Import declined or timed out. No profile imported.");
                target=await Read<byte[]>(stream,cancel);
                Validate(target);
                if(update){
                    var incoming=Store.Parse(target,id);
                    if(incoming.Account!=meta!.Account||incoming.Scav!=meta.Scav||incoming.Username!=meta.Username)
                        throw new InvalidDataException("Profile identity changed. Automatic update blocked.");
                }
            }else{
                var answer=await Read<Ack>(stream,cancel);
                while(answer==new Ack("approval",hash)){
                    progress?.Invoke("Waiting for host approval…");
                    await Write(stream,answer,cancel);
                    answer=await NextPulse(stream,cancel);
                }
                if(answer==new Ack("active",hash))throw new ProfileInUse();
                if(answer==decline)throw new InvalidOperationException("Import declined or timed out. No profile imported.");
                if(answer!=permit)throw new InvalidDataException("Import approval missing.");
                Stable();
                await Write(stream,local!,cancel);
            }
        }
        if(target==null)throw new InvalidDataException("Missing profile.");
        // While playing, only the host can supply a new snapshot. Never let a peer
        // change local backup policy. Startup imports retain pre-replacement copies.
        bool checkpoint=phase=="pull";
        bool major=source.Raid!=clientSave.Raid||source.XP!=clientSave.XP||source.Level!=clientSave.Level;
        if(checkpoint){
            if(major||!store.Policy.MajorOnly)store.Archive(id,target);
        }else if(dir!=Direction.Same||last==null||!store.Policy.MajorOnly){
            store.Archive(id,local);
        }
        string label=dir switch{Direction.ToGuest=>"Host → Client",Direction.ToHost=>"Client → Host",_=>"Already in sync"};

        async Task Agree(string step){
            var ack=new Ack(step,hash);
            if(await Exchange(stream,pair.Host,ack,cancel)!=ack)throw new InvalidDataException("Peer verification missing.");
        }
        if(!Store.Same(store.Load(id),local))throw new IOException("Profile changed. Review before retrying.");
        progress?.Invoke("Verifying saves…");
        await Agree("ready");
        Stable();
        if(phase=="pull"&&receive&&pair.Host)throw new InvalidOperationException("Read-only session.");
        if(receive){if(apply!=null)await apply(local,target);else store.Apply(id,local,target,archive:!checkpoint);}
        if(!Store.Same(store.Load(id),target))throw new IOException("File mismatch after sync.");
        await Agree("verified");
        if(!Store.Same(store.Load(id),target))throw new IOException("Profile changed before confirmation.");
        var rec=new Receipt(id,hash,DateTimeOffset.UtcNow,label,pair.Pin,File.GetLastWriteTimeUtc(store.FileOf(id)).Ticks,source.Raid,pair.Host);
        store.Write(ReceiptPath(store,pair),rec);
        await Agree("saved");
        store.Write("history/"+id+"/"+Guid.NewGuid().ToString("N")+".json",rec);

    }
    internal static Card[] MenuFor(Store store,Pair p)
    {
        if(!p.Host||!Peers.Known(store,p))return [];
        return store.Candidates().Select(c=>new Card(c.Id,c.Name,c.Level)).ToArray();
    }
    // Do not hold the profile operation lock while waiting for the next client.
}
