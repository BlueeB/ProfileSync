using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Servers;

namespace ProfileSync;

internal static class Hub
{
    internal static Store Store=null!;
    internal static bool WebAllowed;
    internal static LiveImport Live=null!;
    internal static BrowserAccess Web=null!;
    // Only serializes administrator edits. Network operations take per-profile turns.
    internal static readonly SemaphoreSlim Operation=new(1,1);
    static SPTarkov.Server.Core.Servers.Ws.SptWebSocketConnectionHandler sockets=null!;
    static SaveServer saves=null!;
    static ProfileActivityService activity=null!;
    internal static Pair? Partner=>Peers.Current(Store);

    internal static void Start(SPTarkov.Server.Core.Servers.Ws.SptWebSocketConnectionHandler connections,Store store,ProfileActivityService state,SaveServer profiles,SPTarkov.Server.Core.Utils.JsonUtil json,bool auth)
    {
        sockets=connections;Store=store;activity=state;saves=profiles;WebAllowed=auth;
        Web=new BrowserAccess(store,TimeProvider.System);
        Live=new LiveImport(saves,json,store);
        try{store.Policy=store.Read<BackupPolicy>("backup-policy.json")??new();}
        catch(Exception){Console.WriteLine("[ProfileSync] Invalid backup policy. Automatic deletion disabled.");}
    }
    internal static string[] Interfaces()=>NetworkInterface.GetAllNetworkInterfaces()
        .Where(n=>n.OperationalStatus==OperationalStatus.Up)
        .OrderByDescending(n=>(n.Name+n.Description).Contains("Radmin",StringComparison.OrdinalIgnoreCase))
        .SelectMany(n=>n.GetIPProperties().UnicastAddresses).Select(a=>a.Address)
        .Where(a=>a.AddressFamily==AddressFamily.InterNetwork&&!IPAddress.IsLoopback(a))
        .Select(a=>a.ToString()).Distinct().ToArray();
    internal static void Safe(Pair p)
    {
        if(!WebAllowed||!Peers.Known(Store,p))throw new InvalidOperationException("Check device pairing.");

        Idle(p.Id);
    }
    internal static readonly LogoutWindow Logouts=new(TimeProvider.System);
    internal static void Logout(string id,string? result){
        Logouts.Forget(id);
        if(saves.ProfileExists(id)&&!saves.IsProfileInvalidOrUnloadable(id)&&!activity.IsInRaid(id))
            Logouts.Confirm(id,activity.GetLastActive(id),result);
    }
    internal static bool InUse(string id){
        var connected=sockets.IsWebSocketConnected(id);
        if(!saves.ProfileExists(id))return connected;
        return Logouts.Blocked(id,activity.GetLastActive(id),activity.ActiveWithinLastMinutes(id,1),connected,activity.IsInRaid(id));
    }
    internal static void Idle(string id){
        if(Ending.ContainsKey(id)||InUse(id))throw new ProfileInUse();
        if(saves.ProfileExists(id)&&saves.IsProfileInvalidOrUnloadable(id))
            throw new InvalidOperationException("Profile unavailable.");
    }
    internal static async Task Flush(string id,CancellationToken cancel){
        Idle(id);await saves.SaveProfileAsync(id,cancel);Idle(id);
    }
    internal static async Task Prepare(Pair p,CancellationToken token)
    {
        Safe(p);
        if(saves.ProfileExists(p.Id)){
            var disk=Store.Load(p.Id)??throw new IOException("Expected profile file missing.");
            if(!Store.Policy.MajorOnly)Store.Archive(p.Id,disk);
            await saves.SaveProfileAsync(p.Id,token);
            var saved=Store.Load(p.Id)??throw new IOException("SPT did not save the profile.");
            if(Transfer.Progress(disk)!=Transfer.Progress(saved)){
                Store.Archive(p.Id,disk,"Conflicts");
                Store.Archive(p.Id,saved,"Conflicts");
                throw new IOException("SPT saved new changes during comparison. Both versions were backed up. Review and retry.");
            }
        }
        Safe(p);
    }
    internal static async Task Copy(string source,string name)
    {
        Idle(source);
        if(!saves.ProfileExists(source))throw new InvalidOperationException("Profile not found.");
        await saves.SaveProfileAsync(source,CancellationToken.None);
        Idle(source);
        string clone=Store.Clone(source,name);
        await saves.LoadProfileAsync(clone,CancellationToken.None);
        if(!saves.ProfileExists(clone)||saves.IsProfileInvalidOrUnloadable(clone))throw new IOException("Could not load the copy.");
    }

    internal static bool Raid(string id)=>!saves.ProfileExists(id)||activity.IsInRaid(id)||
        Store.Read<Mark>("seen/"+Store.Id(id)+".json")?.Raid==true||Ending.ContainsKey(id);
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<string,bool> Ending=new();
    static readonly SemaphoreSlim Capacity=new(32,32);
    internal static async Task Run(CancellationToken token){
        while(!token.IsCancellationRequested){
            try{
                if(!WebAllowed||Web.Address is not {} local){
                    Status=WebAllowed?"Ready to pair":"Enable SPT web authentication";
                    await Task.Delay(1500,token);continue;
                }
                
                using var listener=new TcpListener(IPAddress.Parse(local),Pairing.Port);
                listener.Start(64);
                Status="Listening";
                while(!token.IsCancellationRequested&&Web.Address==local){
                    using var wake=CancellationTokenSource.CreateLinkedTokenSource(token);
                    wake.CancelAfter(2000);
                    TcpClient client;
                    try{client=await listener.AcceptTcpClientAsync(wake.Token);}
                    catch(OperationCanceledException)when(!token.IsCancellationRequested){continue;}
                    if(!Capacity.Wait(0)){client.Dispose();continue;}
                    _=Task.Run(()=>Handle(client,local,token));
                }
            }catch(OperationCanceledException)when(token.IsCancellationRequested){break;}
            catch(Exception){
                Status="Listener unavailable. Check the host address and port.";
                await Task.Delay(2000,token);
            }
        }
    }
    static async Task Handle(TcpClient incoming,string local,CancellationToken token){
        using(incoming)
        try{
            var address=((IPEndPoint)incoming.Client.RemoteEndPoint!).Address.ToString();
            var peer=Peers.All(Store).SingleOrDefault(p=>p.Host&&p.Local==local&&p.Remote==address);
            if(!WebAllowed)return;
            if(peer==null){
                if(Web.CanEnroll)await GameLink.Enroll(incoming,Store,(key,pin,id)=>WebAllowed&&Web.Claim(local,address,key,pin,id),token);
                return;
            }
            var p=peer;
            void Guard(){
                token.ThrowIfCancellationRequested();
                if(!WebAllowed||!Peers.Known(Store,p))throw new InvalidOperationException("Pairing changed.");
            }
            await Transfer.Connect(Store,peer,"listen",Timeout.InfiniteTimeSpan,token,
                (prompt,ct)=>Approve(p,prompt,ct),()=>Prepare(p,token),Guard,
                (old,data)=>Live.Replace(p.Id,old,data,()=>{Guard();Safe(p);}),
                selected:next=>p=next,inUse:InUse,accepted:incoming,inRaid:Raid,
                completed:verified=>{
                    try{
                        if(Transfer.Last(Store,verified) is {} receipt)
                            LastEvent=$"{receipt.Time.LocalDateTime:HH:mm:ss} · …{verified.Id[^6..]} · {receipt.Action}";
                        Store.Prune(verified.Id,DateTime.UtcNow);
                    }catch(Exception){Console.WriteLine("[ProfileSync] Host backup cleanup failed. Check storage.");}
                });
        }catch(Exception e){
            if(e is not (ProfileInUse or OperationCanceledException))
                LastEvent=DateTime.Now.ToString("HH:mm:ss")+" · "+(e is InvalidDataException or InvalidOperationException?e.Message:"Connection interrupted. Check client status.");
        }finally{Capacity.Release();}
    }
    internal static volatile string Status="Starting",LastEvent="";
    internal sealed record Request(Pair Client,ImportPrompt Offer,TaskCompletionSource<bool> Reply);
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<string,Request> Pending=new();
    internal static async Task<bool> Approve(Pair pc,ImportPrompt prompt,CancellationToken cancel,Action? guard=null){
        guard??=()=>Safe(pc);
        guard();
        var req=new Request(pc,prompt,new(TaskCreationOptions.RunContinuationsAsynchronously));
        if(!Pending.TryAdd(pc.Id,req))throw new InvalidOperationException("Approval already pending.");
        try{
            var answer=req.Reply.Task.WaitAsync(TimeSpan.FromSeconds(90),cancel);
            while(!answer.IsCompleted){
                await Task.WhenAny(answer,Task.Delay(1000,cancel));
                cancel.ThrowIfCancellationRequested();guard();
            }
            return await answer;
        }catch(TimeoutException){return false;}
        finally{Pending.TryRemove(pc.Id,out _);}
    }
}
