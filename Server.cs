using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Servers;

namespace ProfileSync;

public record Metadata : IModMetadata, SPTarkov.Server.Web.IModBlazorMetadata
{
    public string? WWWRootUrl {get;init;}="profilesync-static";
    public string? HomePage {get;init;}="/profilesync";
    public string? HomePageDescription {get;init;}="Manage paired clients, imports and conflicts.";
    public string ModGuid { get; init; } = "org.profilesync.spt";
    public string Name { get; init; } = "ProfileSync";
    public string Author { get; init; } = "BlueeB";
    public List<string>? Contributors { get; init; } = [];
    public SemanticVersioning.Version Version { get; init; } = new("0.7.7");
    public SemanticVersioning.Range SptVersion { get; init; } = new("=5.0.1");
    public bool HasPrepatcher { get; init; }
    public List<string>? Incompatibilities { get; init; } = [];
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; } = [];
    public string? Url { get; init; } = "https://github.com/BlueeB/ProfileSync";
    public string License { get; init; } = "MIT";
}

// Initialisation runs before SPT reads profiles. The lease excludes older offline tools.
[Injectable(TypePriority = OnLoadOrder.SaveCallbacks - 1)]
public class Gate(SPTarkov.Server.Core.Servers.Ws.SptWebSocketConnectionHandler connections, ProfileActivityService activity, SaveServer saves, SPTarkov.Server.Core.Utils.JsonUtil json, SPTarkov.Server.Core.Models.Spt.Config.HttpConfig http) : IOnLoad
{
    // Each request router can have a different instance. Observe the completed
    // action without replacing any route, modifying the response or saving again.
    static void AfterAction(Router __instance,IOnAfterEventRequestData __0){
        if(__0 is not StaticDynamicOnAfterEventRequestData request)return;
        try{
            if(request.Url=="/client/match/local/end"){
                if(request.Result is not string result)return;
                using var response=System.Text.Json.JsonDocument.Parse(result);
                if(response.RootElement.GetProperty("err").GetInt32()==0){
                    Hub.Store.Mark(request.SessionId.ToString(),false);
                    var id=request.SessionId.ToString();
                    try{
                        if(Hub.Partner is {Host:true} pc&&Peers.Known(Hub.Store,pc)&&!Hub.Store.IsPrivate(id))
                            Hub.Store.ConfirmRaid(id);
                    }catch(Exception){Console.WriteLine("[ProfileSync] Raid backup unavailable. Check storage and the host save.");}
                    finally{Hub.Ending.TryRemove(id,out _);}
                }
            }else if(request.Url=="/client/match/local/start" && request.Result is string started){
                using var response=System.Text.Json.JsonDocument.Parse(started);
                if(response.RootElement.GetProperty("err").GetInt32()==0)
                    Hub.Ending[request.SessionId.ToString()]=true;
            }else if(request.Url=="/client/game/logout")
                Hub.Logout(request.SessionId.ToString(),request.Result as string);
            else if(request.Url is "/client/game/start" or "/client/game/keepalive" or "/client/game/config")
                Hub.Logouts.Forget(request.SessionId.ToString());
        }catch(Exception){Console.WriteLine("[ProfileSync] Session check unavailable. Using standard inactivity checks.");}
    }
    static void BeforeAction(IOnBeforeEventRequestData __0){
        if(__0 is StaticDynamicOnBeforeEventRequestData r && r.Url=="/client/match/local/end")
            Hub.Ending[r.SessionId.ToString()]=true;
    }
    // Add links to the response copy, never to the global SIC page registry.
    private static void Links(List<SPTarkov.Server.Core.Models.Spt.Launcher.ModPage> __result){
        __result.RemoveAll(p=>p.HomePage is "/profilesync" or "/profilesync/client");
        __result.Add(new(){Name="ProfileSync Client · Initial Setup",HomePage="/profilesync/client",Description="Link this installation once. Import a local save only if needed. Choose characters in the launcher."});
        __result.Add(new(){Name="ProfileSync Host · Initial Setup (Admin)",HomePage="/profilesync",Description="Host administrators only. Generate codes and approve incoming imports."});
    }
    private static FileStream? lease;
    internal static Store? Current;
    public Task OnLoadAsync(CancellationToken ct)
    {
        if (lease != null) return Task.CompletedTask;
        var store = new Store(AppContext.BaseDirectory,Role.Host);
        lease = store.Lock();
        Current = store;
        Hub.Start(connections,store,activity,saves,json,http.WebAuthenticationConfig?.Enabled==true);
        try{
            var hook=new HarmonyLib.Harmony("org.profilesync.spt.logout");
            hook.Patch(HarmonyLib.AccessTools.Method(typeof(Router),"TriggerOnBeforeAction"),
                prefix:new HarmonyLib.HarmonyMethod(typeof(Gate),nameof(BeforeAction)));
            hook.Patch(HarmonyLib.AccessTools.Method(typeof(Router),"TriggerOnAfterAction"),
                postfix:new HarmonyLib.HarmonyMethod(typeof(Gate),nameof(AfterAction)));
        }catch(Exception){Console.WriteLine("[ProfileSync] Logout detection unavailable. Waiting one minute after activity.");}
        new HarmonyLib.Harmony("org.profilesync.spt.links").Patch(
            HarmonyLib.AccessTools.Method(typeof(SPTarkov.Server.Core.Controllers.LauncherV2Controller),"ModPages"),
            postfix:new HarmonyLib.HarmonyMethod(typeof(Gate),nameof(Links)));
        store.StartSession(Environment.ProcessId);
        Console.WriteLine("[ProfileSync] Launcher page ready. Live profiles protected.");
        return Task.CompletedTask;
    }
}

[Injectable(TypePriority=OnLoadOrder.PostLoad+100)]
public class Background(Microsoft.Extensions.Hosting.IHostApplicationLifetime lifetime):IOnLoad
{
    public Task OnLoadAsync(CancellationToken ct){
        _=Task.Run(()=>Hub.Run(lifetime.ApplicationStopping));
        return Task.CompletedTask;
    }
}

[Injectable]
public class Presence(ProfileActivityService activity, SaveServer saves) : IOnUpdate
{
    private readonly Dictionary<string,bool> observed = new();
    public Task<bool> OnUpdateAsync(long secondsSinceLastRun, CancellationToken ct)
    {
        if (Gate.Current is not { } store) return Task.FromResult(false);
        foreach (var id in activity.GetActiveProfileIdsWithinMinutes(5))
        {
            if (!Store.ValidId(id) || !saves.ProfileExists(id) || saves.IsProfileInvalidOrUnloadable(id)) continue;
            bool raid = activity.IsInRaid(id);
            if (observed.TryGetValue(id, out var prev) && prev == raid) continue;
            store.Mark(id,raid);
            observed[id]=raid;
        }
        return Task.FromResult(true);
    }
}
