using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using Comfort.Common;
using EFT;
using Fika.Core.Main.Utils;
using HarmonyLib;
using SPTushonka.Common.Http;
using UnityEngine;
using UTask=Il2CppSystem.Threading.Tasks.Task;
using Promise=Il2CppSystem.Threading.Tasks.TaskCompletionSource<bool>;

namespace ProfileSync;

public sealed class ConfigurationManagerAttributes {
    public Action<ConfigEntryBase>? CustomDrawer;
    public bool? HideDefaultButton=true;
}

[BepInPlugin("org.profilesync.spt","BlueeB-ProfileSync","0.7.7")]
[BepInDependency("com.fika.headless",BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("com.sptushonka.core","5.0.1")]
[BepInDependency("com.fika.core","3.0.0")]
public class Plugin:BasePlugin {
    internal static Plugin Mod=null!;
    internal Store Disk=null!;
    internal string Sid="", Local="", Remote="";
    internal ConfigEntry<bool> Auto=null!, Notices=null!, MajorOnly=null!, OnExit=null!;
    internal ConfigEntry<int> Interval=null!,Retention=null!;
    private CancellationTokenSource? active;
    internal void CancelSync(){
        try{Volatile.Read(ref active)?.Cancel();}catch(ObjectDisposedException){}
    }
    internal volatile string Status="Not paired";
    internal bool Armed, Proceed, Ready;
    internal volatile bool Session;
    internal Promise? Gate;
    internal TarkovApplication App=null!;
    internal EGameMode Mode;
    internal Task? Worker;
    internal volatile Review? Preview;
    internal TaskCompletionSource<Direction>? Decision;
    internal volatile bool Problem,CanReconnect;
    internal readonly ConcurrentQueue<string> Messages=new();
    string warned="";
    internal bool Busy=>Worker is {IsCompleted:false};
    internal void Note(string message,bool updateStatus=true){
        if(updateStatus)Status=message;
        Log.LogInfo(message);
        Messages.Enqueue(message);
    }
    void ActionRow(string key,string label,Action action){
        void Run(){
            try{if(Busy){Note("Sync in progress");return;}action();}
            catch(Exception e){Note(e is InvalidDataException?e.Message:"Action failed. Check pairing and local files.");}
        }
        var attr=new ConfigurationManagerAttributes{CustomDrawer=_=>{
            if(GUILayout.Button(label,Array.Empty<GUILayoutOption>()))Run();
        }};
        var entry=Config.Bind("Connection",key,false,new ConfigDescription(label,null,attr));
        entry.Value=false;
        entry.SettingChanged+=(_,_)=>{if(entry.Value){entry.Value=false;Run();}};
    }
    internal void EnsureIdle(){
        foreach(var proc in System.Diagnostics.Process.GetProcessesByName("SPT.Server")){
            using(proc){
                if(proc.HasExited)continue;
                if(string.Equals(Path.GetDirectoryName(proc.MainModule?.FileName),Disk.Root,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Stop the local SPT server before syncing.");
            }
        }
    }
    internal volatile bool NeedsLink;
    internal volatile bool Linked;
    internal bool RememberAfterLink;
    internal string? LinkPayload;
    internal void PairGame(){
        if(Busy)return;
        try{
            var payload=GUIUtility.systemCopyBuffer;
            var key=LaunchKey.Parse(payload,Remote);
            RememberAfterLink=key.Auto;LinkPayload=payload;
            Status="Verifying the host and connecting this game…";
            var stop=new CancellationTokenSource();
            Volatile.Write(ref active,stop);
            Worker=Task.Run(async()=>{
                try{
                    EnsureIdle();
                    using var lease=Disk.Lock();
                    await GameLink.Join(Disk,key,Sid,Local,stop.Token,reconnect:true);
                    Linked=true;
                }catch(Exception e){
                    LinkPayload=null;Status=e is InvalidDataException or InvalidOperationException?e.Message:"Link failed. Check the VPN and host, then copy a fresh game link in Initial Setup.";
                    Log.LogWarning("Game link failed ("+e.GetType().Name+").");
                }finally{
                    Interlocked.CompareExchange(ref active,null,stop);
                    stop.Dispose();
                }
            });
        }catch(Exception e){Status=e is InvalidDataException?e.Message:"Copy a fresh game link from ProfileSync Client on this host.";}
    }
    public override void Load(){
        Mod=this;
        try{
            if(FikaBackendUtils.IsHeadless||IL2CPPChainloader.Instance.Plugins.ContainsKey("com.fika.headless"))return;
            var Launcher=new Uri(RequestHandler.Host);
            var ip=Pairing.Address(Launcher.Host);
            if(!Peers.RemoteGame(ip))return;
            Remote=ip.ToString();
            Sid=Store.Id(RequestHandler.SessionId);
            var root=Path.Combine(Path.GetDirectoryName(Environment.ProcessPath!)!,"SPT_Runtime");
            Disk=new Store(root,Role.Client);
            var existing=Peers.Current(Disk);
            if(existing!=null){
                if(existing.Remote!=Remote||existing.Port!=Pairing.Port){Log.LogInfo("Unpaired destination. No sync.");return;}
                Local=existing.Local;
            }else{
                using var route=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp);
                route.Connect(ip,Pairing.Port);
                Local=((IPEndPoint)route.LocalEndPoint!).Address.ToString();
                if(Local==Remote)return;
            }
            // BepInEx uses the plugin GUID as the settings filename.
            var oldConfig=Path.Combine(Path.GetDirectoryName(Config.ConfigFilePath)!,"org.profilesync.client.cfg");
            if(File.Exists(oldConfig)&&(!File.Exists(Config.ConfigFilePath)||new FileInfo(Config.ConfigFilePath).Length==0)){
                File.Copy(oldConfig,Config.ConfigFilePath,true);
                Config.Reload();
            }
            Auto=Config.Bind("Selected profile","AutoSync "+Sid,true,"Compare this launcher profile before loading and save verified host changes locally.");
            ConfigEntry<int> Number(string section,string name,string unit,int initial,int max,string description)=>
                Config.Bind(section,name+" ("+unit+")",initial,new ConfigDescription(description,
                    new AcceptableValueRange<int>(0,max),new System.ComponentModel.DisplayNameAttribute(name+" ["+unit+"]")));
            Interval=Number("Automatic Saving","Save in menu interval","min",5,60,
                "Minutes between host checks outside raids. Set to 0 for no timer. Returning from a raid still triggers a save.");
            OnExit=Config.Bind("Automatic Saving","Save on exit",true,"Check for the last available host save when closing the game. Wait up to two seconds.");
            Notices=Config.Bind("Automatic Saving","Show notifications",true,"Show verified saves and warnings in game.");
            MajorOnly=Config.Bind("Backups","Keep only major backups",true,
                "Keep raid results and XP or level changes. Regular menu updates replace the local save. Safety copies for imports and conflicts remain enabled.");
            Retention=Number("Backups","Delete backups older than","days",0,3650,
                "0 disables deletion. After sync, remove expired backups for this local character. Keep the newest backup and all conflicts.");
            ActionRow("Save","Check for a new host save",()=>{
                if(!Session||!Ready||Singleton<GameWorld>.Instance!=null){Note("Sync at launch first. Only available in menus.");return;}
                Start(true,true);
            });
            ActionRow("Status","Show sync status",()=>{Messages.Enqueue((NeedsLink?"Game not linked":("Device paired · AutoSync "+(Auto.Value?"on":"off")+" for this character"))+" · "+Status);});
            {
                NeedsLink=existing==null;
                Status=NeedsLink?"To sync, close the game and open ProfileSync Client · Initial Setup in the launcher.":"Choose a sync option before loading";
                var h=new Harmony("org.profilesync.spt");
                h.Patch(AccessTools.Method(typeof(TarkovApplication),"CreateBackend"),prefix:new HarmonyMethod(typeof(Plugin),nameof(Before)));
                Armed=true;
            }
            AddComponent<Watch>();
            if(Armed&&!NeedsLink&&Auto.Value)Start(false);
        }catch(Exception e){Log.LogError("ProfileSync unavailable. Check the launcher host, profile and local files. "+e.GetType().Name);}
    }
    static bool Before(TarkovApplication __instance,EGameMode __0,ref UTask __result){
        var m=Mod;
        if(!m.Armed||m.Proceed)return true;
        if(m.Gate==null){
            m.App=__instance;m.Mode=__0;m.Gate=new Promise();
            
            m.Log.LogInfo("Holding backend until comparison finishes.");
        }
        __result=m.Gate.Task;
        return false;
    }
    async Task<Direction> Choose(Review review,CancellationToken cancel){
        Decision=new(TaskCreationOptions.RunContinuationsAsynchronously);
        Preview=review;
        try{return await Decision.Task.WaitAsync(TimeSpan.FromSeconds(110),cancel);}
        catch(TimeoutException){return Direction.Conflict;}
        finally{Preview=null;Decision=null;}
    }
    internal void Start(bool pull,bool manual=false,bool exit=false){
        if(Busy)return;
        Problem=false;CanReconnect=false;
        var stop=new CancellationTokenSource();
        Volatile.Write(ref active,stop);
        if(exit)stop.CancelAfter(1800);
        var policy=new BackupPolicy(MajorOnly.Value,Retention.Value);
        Status=pull?"Checking host save":"Comparing saves. Incoming conflicts require host approval.";
        Worker=Task.Run(async()=>{
            try{
                var cancel=stop.Token;
                EnsureIdle();
                using var lease=Disk.Lock();
                Disk.Policy=policy;
                var pc=Peers.Current(Disk);
                if(pc==null||pc.Host||pc.Remote!=Remote||pc.Local!=Local)throw new InvalidDataException("Pair the correct host first.");
                if(pc.Id!=Sid)pc=Peers.Select(Disk,pc,Sid);
                var prior=Transfer.Last(Disk,pc);
                if(pull&&(prior==null||!Session))throw new InvalidDataException("No verified comparison for this session.");
                bool delayed=false;
                void Progress(string message){
                    Status=message;
                    if(message.Contains("Waiting")||message.Contains("Retrying")){
                        if(!delayed&&pull&&!exit)Messages.Enqueue(message);
                        delayed=true;
                    }
                }
                async Task Attempt(){
                    EnsureIdle();
                    try{
                        await Transfer.Connect(Disk,pc,pull?"pull":"once",TimeSpan.FromSeconds(pull?7:4),cancel,
                            (_,_)=>Task.FromResult(false),check:EnsureIdle,resolve:pull?null:Choose,
                            waiting:show=>{if(show)Progress("Waiting for the host…");},progress:Progress);
                    }catch(OperationCanceledException)when(!cancel.IsCancellationRequested){
                        throw new TimeoutException("Connection timed out.");
                    }
                }
                if(exit)await Attempt();
                else await Transfer.Retry(Attempt,Progress,cancel,startup:!pull);
                var rec=Transfer.Last(Disk,pc);
                if(rec==null||Disk.Load(Sid) is not {} bytes||Transfer.Progress(bytes)!=rec.Hash)
                    throw new IOException("Verification failed.");
                Session=true;
                if(!exit){
                    try{Disk.Prune(Sid,DateTime.UtcNow);}
                    catch(Exception){Note("Saved, but backup cleanup failed. Check local files.");}
                }
                var when=rec.Time.LocalDateTime.ToString("HH:mm:ss");
                warned="";
                Status="Last verified sync · "+when+" · "+rec.Action;
                if(rec.Time!=prior?.Time&&rec.Action=="Host → Client")Note("Saved locally · "+when,false);
                else if(!pull||manual||delayed)Note(rec.Action=="Client → Host"&&!pull?"Host updated · "+when:"Already in sync",false);
            }catch(OperationCanceledException)when(stop.IsCancellationRequested){
                Problem=!pull;CanReconnect=!pull;
                Status="Sync cancelled. Check both saves before playing.";
            }
            catch(Exception e){
                CanReconnect=!pull&&Transfer.ConnectionFailure(e);
                var reason=CanReconnect?"Cannot verify the saved pairing. Check the host and VPN. If the host removed this device, repeat Initial Setup.":e switch{
                    InvalidDataException or InvalidOperationException or TimeoutException=>e.Message,
                    OperationCanceledException=>"Timed out. Check the host and retry.",
                    _=>"Sync not verified. Check pairing, VPN and local files."
                };
                if(pull&&e is InvalidDataException or InvalidOperationException)Session=false;
                Problem=!pull;
                Status=reason;
                if(!pull)Log.LogWarning("Startup sync ("+e.GetType().Name+"). "+reason);
                else if(manual||warned!=reason){warned=reason;Note(reason);}
            }finally{
                Interlocked.CompareExchange(ref active,null,stop);
                stop.Dispose();
            }
        });
    }
}

public class Watch:MonoBehaviour {
    public Watch(IntPtr p):base(p){}
    private UTask? pending;
    private readonly MenuTimer timer=new();
    private double nextMessage;
    private bool leaving, skipped;
    public void OnApplicationQuit(){
        leaving=true;
        var m=Plugin.Mod;
        if(!m.Ready||!m.Session||!m.OnExit.Value||Singleton<GameWorld>.Instance!=null){m.CancelSync();return;}
        if(!m.Busy)m.Start(true,exit:true);
        if(m.Worker?.Wait(2000)==false)m.CancelSync();
    }
    public void Update(){
        var m=Plugin.Mod;
        if(leaving)return;
        if(m.Linked&&!m.Busy&&!skipped){
            m.Linked=false;m.NeedsLink=false;
            try{
                if(m.LinkPayload!=null&&GUIUtility.systemCopyBuffer==m.LinkPayload)GUIUtility.systemCopyBuffer="";
            }catch(Exception){}finally{m.LinkPayload=null;}
            m.Auto.Value=m.RememberAfterLink;
            m.Note("Device paired · AutoSync "+(m.Auto.Value?"on":"off")+" for this character");
            m.Start(false);
        }
        if(!m.Proceed&&m.Gate!=null&&(skipped||(m.Session&&!m.Busy))){
            m.Proceed=true;
            try{pending=m.App.CreateBackend(m.Mode);}
            catch{m.Gate.SetCanceled();m.Log.LogError("Backend could not start.");return;}
        }
        if(pending!=null&&pending.IsCompleted){
            var original=pending;pending=null;
            if(original.IsCanceled)m.Gate!.SetCanceled();
            else if(original.IsFaulted)m.Gate!.SetException(original.Exception);
            else{m.Gate!.SetResult(true);m.Log.LogInfo("Backend resumed.");}
        }
        if(Time.frameCount%20!=0)return;
        var now=Time.realtimeSinceStartup;
        if(Singleton<GameWorld>.Instance!=null){m.Ready=false;timer.InRaid();if(m.Busy&&m.Session)m.CancelSync();return;}
        var profile=Singleton<ClientApplication<IEftSession>>.Instance?.Session?.Profile;
        if(profile?.Info==null||profile.ProfileId!=m.Sid){m.Ready=false;return;}
        if(!m.Ready){m.Ready=true;nextMessage=now+3;m.Log.LogInfo("Launcher character loaded.");}
        if(m.Session&&!m.Busy&&timer.Due(now,m.Interval.Value))m.Start(true);
        if(now>=nextMessage&&m.Messages.TryPeek(out var message)){
            try{
                if(m.Notices.Value)FikaGlobals.DisplayMessage("ProfileSync · "+message);
                m.Messages.TryDequeue(out _);
                nextMessage=now+4;
            }catch{nextMessage=now+2;}
        }
    }
    private static string Describe(Offer o)=>$"{o.Name}   ·   Level {o.Level}   ·   {o.XP:N0} XP   ·   {new DateTime(o.FileTicks,DateTimeKind.Utc).ToLocalTime():yyyy-MM-dd HH:mm:ss}   ·   {o.Digest?[..8]}";
    public void OnGUI(){
        var m=Plugin.Mod;
        if(m.Gate==null||m.Proceed||m.Session||skipped)return;
        GUI.depth=-10000;
        float height=m.NeedsLink?212f:m.Preview!=null||m.Busy?260f:m.Problem?218f:146f;
        float x=(Screen.width-620)/2f,y=(Screen.height-height)/2f;
        GUI.Box(new Rect(x,y,620,height),m.NeedsLink?"ProfileSync   /   Initial Setup required":"ProfileSync   /   Before loading your character");
        bool Button(int n,string label)=>GUI.Button(new Rect(x+16+198*n,y+height-58,190,40),label);
        void Line(int offset,string text)=>GUI.Label(new Rect(x+18,y+offset,584,58),text);
        if(m.NeedsLink){
            Line(32,m.Status);
            Line(92,"Already copied a game link? Connect below. Switching characters requires no new code.");
            if(!m.Busy&&!m.Linked){
                if(Button(0,"Connect from clipboard"))m.PairGame();
                if(Button(2,"Do not sync"))skipped=true;
            }
        }else if(m.Preview is {} review){
            Line(32,"Both saves were archived. Choose the version to keep on both PCs.");
            Line(65,"HOST      "+Describe(review.Host));
            Line(98,"CLIENT   "+Describe(review.Client));
            var lower=review.Host.Level<review.Client.Level||review.Host.XP<review.Client.XP?"host":
                review.Client.Level<review.Host.Level||review.Client.XP<review.Host.XP?"client":"";
            Line(131,lower==""?"Use client requires host approval. Timestamps alone do not prove progress.":
                "The "+lower+" has less progress. Verify the game folder before replacing a save.");
            if(lower!="")Line(155,"The client file is from this game installation. Cancel if this is the wrong folder.");
            if(Button(0,"Use host"))m.Decision?.TrySetResult(Direction.ToGuest);
            if(Button(1,"Use client"))m.Decision?.TrySetResult(Direction.ToHost);
            if(Button(2,"Cancel sync"))m.Decision?.TrySetResult(Direction.Conflict);
        }else if(m.Busy){
            Line(55,m.Status);
            Line(110,"Your character will load after synchronization.");
            if(Button(1,"Cancel sync"))m.CancelSync();
        }
        else{
            if(m.Problem){
                Line(36,m.Status);
                Line(98,m.CanReconnect?"Copy a new game link in ProfileSync Client, then connect below.":"Continuing without sync keeps progress on the host for this session.");
                if(m.CanReconnect&&Button(1,"Connect from clipboard"))m.PairGame();
                if(Button(0,"Retry"))m.Start(false);
                if(Button(2,"Continue without sync"))skipped=true;
            }else{
                GUI.Label(new Rect(x+18,y+28,386,52),m.Status);
                if(GUI.Button(new Rect(x+414,y+30,190,34),"Connect from clipboard"))m.PairGame();
                if(Button(0,"Sync this session"))m.Start(false);
                if(!m.Auto.Value&&Button(1,"Enable AutoSync")){m.Auto.Value=true;m.Start(false);}
                if(Button(2,"Do not sync"))skipped=true;
            }
        }
    }
}
