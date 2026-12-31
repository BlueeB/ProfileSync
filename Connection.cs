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

internal static partial class Transfer
{
    internal static bool ConnectionFailure(Exception e)=>e is LinkLost or SocketException or EndOfStreamException or TimeoutException or AuthenticationException;
    internal static async Task Retry(Func<Task> attempt,Action<string> progress,CancellationToken cancel,bool startup=false){
        int delay=1,busyRetries=0;
        while(true){
            cancel.ThrowIfCancellationRequested();
            try{await attempt();return;}
            catch(Exception e)when(e is LinkLost or SocketException or EndOfStreamException or TimeoutException or ProfileInUse){
                cancel.ThrowIfCancellationRequested();
                // The game is waiting at startup. An unrecognized client cannot
                // fix its registration by repeatedly opening the same connection.
                if(startup&&(ConnectionFailure(e)||++busyRetries>4))throw;
                progress(e is ProfileInUse?"Profile busy. Waiting for the host…":"Connection interrupted. Retrying…");
                await Task.Delay(TimeSpan.FromSeconds(delay),cancel);
                delay=Math.Min(15,delay*2);
            }
        }
    }

    // While queued or awaiting approval, both ends acknowledge each pulse.
    // The active request wakes a waiter immediately. No disconnected waiter
    // can keep a slot indefinitely.
    static async Task Pulse(Stream stream,Ack message,Task ready,CancellationToken cancel){
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(12));
        if(await Exchange(stream,true,message,limit.Token)!=message)
            throw new InvalidDataException("Invalid waiting response.");
        if(!ready.IsCompleted)await Task.WhenAny(ready,Task.Delay(2000,cancel));
        cancel.ThrowIfCancellationRequested();
    }
    static async Task<Ack> NextPulse(Stream stream,CancellationToken cancel){
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(18));
        try{return await Read<Ack>(stream,limit.Token);}
        catch(OperationCanceledException)when(!cancel.IsCancellationRequested){throw new TimeoutException("Lost contact with host.");}
    }

    internal static async Task<TcpClient> Accept(Store store,Pair host,CancellationToken token,Action ready){
        using var listener=new TcpListener(IPAddress.Parse(host.Local),host.Port);
        listener.Start(16);
        ready();
        while(true){
            var client=await listener.AcceptTcpClientAsync(token);
            try{
                var addr=((IPEndPoint)client.Client.RemoteEndPoint!).Address.ToString();
                if(Peers.All(store).Any(p=>p.Host&&p.Remote==addr))return client;
            }catch{client.Dispose();throw;}
            client.Dispose();
        }
    }

    internal static async Task<string> Connect(Store store,Pair pair,string phase,TimeSpan timeout,CancellationToken token,
        Func<ImportPrompt,CancellationToken,Task<bool>> approve,Func<Task>? prepare=null,Action? check=null,Func<byte[]?,byte[],Task>? apply=null,
        Func<Card[],CancellationToken,Task<string>>? choose=null,Action<Pair>? selected=null,Func<string,bool>? inUse=null,Func<Review,CancellationToken,Task<Direction>>? resolve=null,Action<bool>? waiting=null,TcpClient? accepted=null,Func<string,bool>? inRaid=null,Action<string>? progress=null,Action<Pair>? completed=null)
    {
        token.ThrowIfCancellationRequested();
        var local=IPAddress.Parse(pair.Local);var remote=IPAddress.Parse(pair.Remote);
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);limit.CancelAfter(timeout);
        using var identity=Identity(store);
        TcpClient client;
        if(pair.Host){
            client=accepted??await Accept(store,pair,limit.Token,()=>{});
            try{
                var addr=((IPEndPoint)client.Client.RemoteEndPoint!).Address.ToString();
                pair=Peers.All(store).SingleOrDefault(p=>p.Host&&p.Remote==addr)
                    ??throw new InvalidOperationException("Client is no longer paired.");
            }catch{client.Dispose();throw;}
        }else{
            async Task<TcpClient> Dial(){
                while(true){
                    limit.Token.ThrowIfCancellationRequested();
                    var attempt=new TcpClient(new IPEndPoint(local,0));
                    try{await attempt.ConnectAsync(remote,pair.Port,limit.Token);return attempt;}
                    catch(SocketException){attempt.Dispose();await Task.Delay(1500,limit.Token);}
                    catch{attempt.Dispose();throw;}
                }
            }
            bool shown=false;
            try{
                var connection=Dial();
                if(waiting!=null && !connection.IsCompleted){
                    await Task.WhenAny(connection,Task.Delay(2000,limit.Token));
                    if(!connection.IsCompleted&&!limit.IsCancellationRequested){
                        shown=true;
                        waiting(true);
                    }
                }
                client=await connection;
            }catch(OperationCanceledException)when(!token.IsCancellationRequested && limit.IsCancellationRequested){
                throw new TimeoutException("The host did not respond. Check host pairing, VPN and TCP 22093.");
            }finally{
                if(shown)waiting?.Invoke(false);
            }
        }
        using(client){
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(!pair.Host&&phase=="once"?5:15));
            bool Verify(X509Certificate? cert)=>cert!=null && Pin(cert)==pair.Pin &&
                cert is X509Certificate2 c && c.NotBefore<=DateTime.Now && c.NotAfter>DateTime.Now;
            using var ssl=new SslStream(client.GetStream(),false,(_,cert,_,_)=>Verify(cert));
            try{
            if(pair.Host)await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions{
                ServerCertificate=identity,ClientCertificateRequired=true,AllowRenegotiation=false,
                EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13},deadline.Token);
            else await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{
                TargetHost="ProfileSync",ClientCertificates=new X509CertificateCollection{identity},
                AllowRenegotiation=false,EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13},deadline.Token);
            }catch(IOException e){
                token.ThrowIfCancellationRequested();throw new LinkLost(e);
            }catch(OperationCanceledException)when(!token.IsCancellationRequested){
                throw new TimeoutException("Connection handshake timed out.");
            }
            if(!ssl.IsMutuallyAuthenticated||!Verify(ssl.RemoteCertificate))throw new AuthenticationException("Device not paired.");
            deadline.CancelAfter(TimeSpan.FromMinutes(4));
            var ct=deadline.Token;
            if(pair.Host?phase!="listen":phase is not ("once" or "auto" or "pull"))throw new InvalidDataException("Invalid sync mode.");
            if(!Peers.Known(store,pair))throw new InvalidOperationException("Pairing changed. Refresh first.");
            using var turn=new Store.Turn(store);
            bool creating=false;
            string id;
            if(pair.Host){
                var cards=MenuFor(store,pair);
                await Write(ssl,new Menu(Version,cards),ct);
                var request=await Read<Intent>(ssl,ct);
                if(request.Version!=Version||request.Host)throw new InvalidDataException("Pairing mismatch.");
                if(request.Id==""&&!request.Automatic){
                    await Write(ssl,new Ack("empty",""),ct);
                    throw new InvalidOperationException("The client could not find a character. Check that character setup is complete in the SPT Launcher.");
                }
                id=Store.Id(request.Id);
                var ready=turn.Join(id);
                while(!ready.IsCompleted){
                    if(!Peers.Known(store,pair))throw new InvalidOperationException("Pairing changed.");
                    deadline.CancelAfter(TimeSpan.FromMinutes(4));
                    await Pulse(ssl,new Ack("queued",id),ready,ct);
                }
                await ready;
                ct.ThrowIfCancellationRequested();
                deadline.CancelAfter(TimeSpan.FromMinutes(4));
                // No metadata from the menu is authoritative after time spent in the queue.
                creating=!File.Exists(store.FileOf(id));
                if((request.DownloadOnly&&creating)||store.IsPrivate(id)||
                   (creating&&Last(store,pair with {Id=id})!=null)){
                    await Write(ssl,new Ack("unavailable",id),ct);
                    throw new InvalidOperationException("Character unavailable. Check the selected character in the SPT Launcher, then retry.");
                }
                if(request.DownloadOnly ? inRaid?.Invoke(id)==true : inUse?.Invoke(id)==true){
                    await Write(ssl,new Ack("active",id),ct);
                    throw new ProfileInUse();
                }
                phase=request.DownloadOnly?"pull":request.Automatic?"auto":"once";

            }else{
                if(phase=="once")deadline.CancelAfter(TimeSpan.FromSeconds(8));
                var menu=await Read<Menu>(ssl,ct);
                deadline.CancelAfter(TimeSpan.FromMinutes(4));
                if(menu.Version!=Version||menu.Profiles==null||menu.Profiles.Length>1000||
                   menu.Profiles.Any(c=>c==null||!Store.ValidId(c.Id)||c.Name==null||c.Name.Length>128||c.Name.Any(char.IsControl)))
                    throw new InvalidDataException("Check the profile list and install the same ProfileSync version on both PCs.");
                if(phase=="auto"&&!Remembered(store,pair))throw new InvalidOperationException("Select a profile first.");
                var selectedId=phase is "auto" or "pull"||choose==null?pair.Id:await choose(menu.Profiles,ct);
                if(selectedId==""&&phase=="once"){
                    await Write(ssl,new Intent(Version,"",false,false),ct);
                    if(await Read<Ack>(ssl,ct)!=new Ack("empty",""))throw new InvalidDataException("Host did not acknowledge the request.");
                    throw new InvalidOperationException("No character available. Bring a local save or finish character setup in the SPT Launcher.");
                }
                id=Store.Id(selectedId);
                if(File.Exists(Path.Combine(store.Data,"private",id)))
                    throw new InvalidOperationException("Private offline character. Choose a co-op profile.");
                if(!menu.Profiles.Any(c=>c.Id==id)&&!File.Exists(store.FileOf(id)))
                    throw new InvalidOperationException("Character unavailable. Check the selected character in the SPT Launcher, then retry.");
                await Write(ssl,new Intent(Version,id,false,phase=="auto",phase=="pull"),ct);
                var reply=await Read<Ack>(ssl,ct);
                bool queued=false;
                while(reply==new Ack("queued",id)){
                    if(!queued)progress?.Invoke("Host busy. Waiting for synchronization…");
                    queued=true;
                    deadline.CancelAfter(TimeSpan.FromMinutes(4));
                    await Write(ssl,reply,ct);
                    reply=await NextPulse(ssl,ct);
                }
                deadline.CancelAfter(TimeSpan.FromMinutes(4));
                if(reply==new Ack("active",id))throw new ProfileInUse();
                if(reply==new Ack("blocked",id))throw new InvalidOperationException("The host could not prepare this save. Check the host dashboard before retrying.");
                if(reply!=new Ack("selected",id))throw new InvalidOperationException("Character unavailable. Check the selected character in the SPT Launcher, then retry.");
            }
            if(!Peers.Known(store,pair))throw new InvalidOperationException("Pairing changed.");
            pair=Peers.Select(store,pair,id);
            selected?.Invoke(pair);
            progress?.Invoke("Synchronizing…");
            void Guard(){
                ct.ThrowIfCancellationRequested();
                if(pair.Host&&(!Peers.Known(store,pair)||store.IsPrivate(id)||(!creating&&!File.Exists(store.FileOf(id)))))
                    throw new InvalidOperationException("Pairing or character availability changed.");
                if(!pair.Host&&phase=="auto"&&!Remembered(store,pair))throw new OperationCanceledException("AutoSync disabled.");
                if(phase=="pull"?inRaid?.Invoke(id)==true:inUse?.Invoke(id)==true)throw new ProfileInUse();
                check?.Invoke();
            }
            long beforeSaveTicks;
            try{
                Guard();
                // SPT may touch the save even when the character is idle.
                beforeSaveTicks=File.Exists(store.FileOf(id))?File.GetLastWriteTimeUtc(store.FileOf(id)).Ticks:0;
                if(phase!="pull"&&prepare!=null)await prepare();
                Guard();
                if(creating&&File.Exists(store.FileOf(id)))throw new IOException("Profile already exists.");
            }catch(Exception e)when(pair.Host&&!ct.IsCancellationRequested){
                await Write(ssl,new Ack(e is ProfileInUse?"active":"blocked",id),ct);
                throw;
            }
            if(pair.Host)await Write(ssl,new Ack("selected",id),ct);
            await Sync(ssl,store,pair,phase,approve,ct,Guard,apply,creating,beforeSaveTicks,resolve,progress);
            completed?.Invoke(pair);
            return phase;
        }
    }
}
