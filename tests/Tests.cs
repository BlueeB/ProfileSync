using ProfileSync;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Security.Cryptography;

var scratch=Directory.CreateTempSubdirectory("ProfileSync-Test-");
try {
    var a=new Store(Path.Combine(scratch.FullName,"one"),Role.Host);
    var b=new Store(Path.Combine(scratch.FullName,"two"),Role.Client);
    string NewId()=>Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
    string id=NewId(),sid=NewId();
    var fixture="test"+id[..6];
    byte[] Make(int xp=0,string? overrideId=null,bool raid=false) => JsonSerializer.SerializeToUtf8Bytes(new{
        info=new{id=overrideId??id,scavId=sid,aid=1200001,username=fixture,wipe=false},
        characters=new{
            pmc=new{_id=id,aid=1200001,savage=sid,Info=new{Nickname=fixture,Level=3,Experience=xp},
              Inventory=new{items=new[]{new{_id="item"}}},Quests=Array.Empty<string>()},
            scav=new{_id=sid,aid=1200001}},
        spt=new{},inraid=new{location=raid?"map":null}});
    void Check(bool success,string label){
        if(!success)throw new Exception("FAIL "+label);Console.WriteLine("OK "+label);
    }
    void Reject(Action action,string label){
        try{action();}catch(Exception e)when(e is InvalidOperationException or InvalidDataException or IOException or JsonException or KeyNotFoundException){Check(true,label);return;}
        throw new Exception("FAIL "+label);
    }
    void Put(Store store,int xp)=>Store.Atomic(store.FileOf(id),Make(xp));
    Put(a,0);
    using(var lease=a.Lock()) Reject(()=>{using var other=a.Lock();},"concurrent access blocked");
    Reject(()=>a.FileOf("../"),"path rejected");
    Reject(()=>a.Apply(id,Make(),Make(0,NewId())),"wrong ID rejected");
    Reject(()=>a.Apply(id,Make(),Make(0,null,true)),"raid rejected");
    Reject(()=>a.Apply(id,Make(),[1,2]),"broken json rejected");
    Reject(()=>a.Apply(id,Make(2),Make(3)),"concurrent change detected");
    string clone=a.Clone(id,"local"+NewId()[..5]);
    var offline=a.Load(clone)!;
    var meta=Store.Parse(offline,clone);
    Check(meta.Account!=1200001&&meta.Scav!=sid&&meta.Id!=id&&Store.Same(a.Load(id),Make()),"separate offline identity");
    a.StartSession(1);a.Mark(id,false);a.Mark(clone,false);
    Check(a.Seen().SequenceEqual(new[]{id}),"exclude private clone");
    a.Mark(id,true);Check(!a.Seen().Any(),"raid mark blocked");a.Mark(id,false);
    using var one=Transfer.Identity(a);using var two=Transfer.Identity(b);
    using var reserve=new TcpListener(IPAddress.Loopback,0);reserve.Start();
    var port=((IPEndPoint)reserve.LocalEndpoint).Port;reserve.Stop();
    var host=new Pair(true,id,Transfer.Pin(two),"127.0.0.1","127.0.0.1",port);
    var guest=host with {Host=false,Pin=Transfer.Pin(one)};
    a.Write("pair.json",host);b.Write("pair.json",guest);
    Reject(()=>Transfer.Remember(b,guest,true),"AutoSync needs a verified baseline");
    var order=new System.Collections.Concurrent.ConcurrentQueue<string>();
    string secondActive="";bool allowHost=true,joinDuringPrompt=false;
    string connectedId="",raidId="";
    var code=Pairing.Code(a,"127.0.0.1",true);
    Check(Pairing.Parse(b,"127.0.0.2",false,code).Pin==Transfer.Pin(one),"pairing codes pin host");
    Reject(()=>Pairing.Parse(b,"127.0.0.2",true,code),"wrong role rejected");
    bool InUse(string key)=>key==connectedId;
    Task<bool> Release(ImportPrompt prompt,CancellationToken ct){throw new Exception("Unexpected client import dialog");}
    Task<bool> Accept(ImportPrompt prompt,CancellationToken ct){order.Enqueue("host");if(joinDuringPrompt)connectedId=secondActive;return Task.FromResult(allowHost);}
    Direction resolution=Direction.Conflict;
    int reviews=0;
    bool warned=false;
    Task<Direction> ReviewSaves(Review menu,CancellationToken ct){
        reviews++;warned=menu.OlderHost;return Task.FromResult(resolution);
    }
    async Task Both(Pair h,Pair g,bool fails=false,string phase="once",Func<Card[],CancellationToken,Task<string>>? pick=null){
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var aa=Transfer.Connect(a,h,"listen",TimeSpan.FromSeconds(8),cts.Token,Accept,inUse:InUse,inRaid:key=>key==raidId);
        var bb=Transfer.Connect(b,g,phase,TimeSpan.FromSeconds(8),cts.Token,Release,choose:pick,resolve:ReviewSaves);
        try{await Task.WhenAll(aa,bb);}catch when(fails&&!aa.IsCompletedSuccessfully&&!bb.IsCompletedSuccessfully){return;}
        if(fails)throw new Exception("Expected rejection on both peers.");
    }
    a.Write("shares.json",new { Peer="shared",Ids=Array.Empty<string>() });
    Check(Transfer.MenuFor(a,host).Single().Id==id,"a legacy empty list does not hide a valid host character");
    Check(Transfer.MenuFor(a,guest).Length==0,"only paired hosts offer a menu");
    var files=new Store(Path.Combine(scratch.FullName,"validation"),Role.Host);
    Put(files,10);
    Store.Atomic(files.FileOf(NewId()),[1,2,3]);
    Check(files.Candidates().Single().Id==id,"malformed file does not hide a valid character");
    Store.Atomic(files.FileOf(id),System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(Make()).Replace(fixture,"headless_test")));
    Check(!files.Candidates().Any(),"headless account is excluded");
    Store.Atomic(files.FileOf(id),Make(25,null,true));
    Check(!files.Candidates().Any(),"raid save excluded from the menu");
    Store.Atomic(files.FileOf(id),System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(Make()).Replace("\"wipe\":false","\"wipe\":true")));
    Check(!files.Candidates().Any(),"unfinished account is excluded");
    await Both(host,guest,true,pick:(menu,ct)=>Task.FromResult(""));
    Check(b.Load(id)==null&&order.IsEmpty&&Transfer.Last(a,host)==null,"empty client asks for access without creating or changing any save");
    Check(a.Character(clone)==null,"private copy excluded by ID");
    Check(Transfer.MenuFor(a,host).Single().Id==id,"only regular characters are visible");
    await Both(host,guest with{Pin=new string('0',64)},true);
    Check(b.Load(id)==null,"unknown TLS certificate blocked");
    await Both(host,guest,true,"after");Check(b.Load(id)==null,"wrong session phase blocked");
    order.Clear();allowHost=false;
    await Both(host,guest);Check(Store.Same(b.Load(id),Make()),"first automatic client import");
    Check(order.IsEmpty,"no import dialogs on host to client transfer");
    await Both(host,guest);Check(order.IsEmpty&&Store.Same(a.Load(id),b.Load(id)),"same saves need no confirmation");
    using(var abortWait=new CancellationTokenSource(TimeSpan.FromSeconds(8))){
        var changes=new List<bool>();
        try{
            await Transfer.Connect(b,guest,"once",TimeSpan.FromSeconds(5),abortWait.Token,Release,
                waiting:visible=>{changes.Add(visible);if(visible)abortWait.Cancel();});
            throw new Exception("expected cancellation");
        }catch(OperationCanceledException){
            Check(changes.SequenceEqual(new[]{true,false}),"waiting hint clears on manual cancellation");
        }
    }
    try{
        await Transfer.Connect(b,guest,"once",TimeSpan.FromMilliseconds(150),default,Release);
        throw new Exception("expected connection timeout");
    }catch(TimeoutException e){
        Check(e.Message.Contains("Check host pairing"),"connection timeout explains the host action");
    }
    Check(!Transfer.Remembered(a,host)&&!Transfer.Remembered(b,guest),"AutoSync defaults off");
    Transfer.Remember(b,guest,true);
    Check(Transfer.Remembered(new Store(b.Root,Role.Client),guest)&&!Transfer.Remembered(a,host),"client-only preference persists");
    Check(!Transfer.Remembered(b,guest with {Id=NewId()})&&!Transfer.Remembered(b,guest with {Pin=new string('A',64)}),"never inherit consent across profiles or devices");
    using(var waitLimit=new CancellationTokenSource(TimeSpan.FromSeconds(14))){
        var changes=new List<bool>();
        var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var clientWait=Transfer.Connect(b,guest,"auto",TimeSpan.FromSeconds(12),waitLimit.Token,Release,
            waiting:visible=>{changes.Add(visible);if(visible)ready.TrySetResult(true);});
        await ready.Task.WaitAsync(waitLimit.Token);
        var lateHost=Transfer.Connect(a,host,"listen",TimeSpan.FromSeconds(9),waitLimit.Token,Accept);
        await Task.WhenAll(lateHost,clientWait);
        Check(changes.SequenceEqual(new[]{true,false})&&Transfer.Last(b,guest)?.Action=="Already in sync",
            "AutoSync retries, clears the hint and proceeds after the host starts listening");
    }
    order.Clear();allowHost=true;Put(b,9);
    connectedId=id;
    var receiptBefore=Transfer.Last(a,host);
    await Both(host,guest,true);
    Check(order.IsEmpty&&Store.Same(a.Load(id),Make())&&Transfer.Last(a,host)==receiptBefore,"connected client blocks manual sync before approval");
    await Both(host,guest,true,"auto");
    Check(order.IsEmpty&&Store.Same(a.Load(id),Make())&&Transfer.Last(a,host)==receiptBefore,"connected client blocks AutoSync");
    connectedId=clone;allowHost=false;
    await Both(host,guest,false,"auto");
    Check(order.IsEmpty&&Store.Same(a.Load(id),Make(9)),"verified client update while another profile is playing requires no prompt");
    Check(File.Exists(Path.Combine(a.Data,"Backups",id,Store.Hash(Make())+".json")),"host backup before automatic update");
    connectedId="";Put(b,11);
    await Both(host,guest,false,"auto");
    Check(order.IsEmpty&&Store.Same(a.Load(id),Make(11)),"repeated automatic update without host confirmation");
    Put(b,9);await Both(host,guest,true,"auto");
    Check(order.IsEmpty&&Store.Same(a.Load(id),Make(11)),"older client cannot automatically overwrite the host");
    Put(b,14);File.SetLastWriteTimeUtc(b.FileOf(id),DateTime.UtcNow.AddDays(-2));
    await Both(host,guest,true,"auto");
    Check(order.IsEmpty&&Store.Same(a.Load(id),Make(11)),"client save predating its baseline requires review");
    Put(b,11);allowHost=true;
    order.Clear();Put(a,12);await Both(host,guest,false,"auto");
    Check(order.IsEmpty&&Store.Same(b.Load(id),Make(12)),"automatic client update is silent");
    Transfer.Remember(b,guest,false);order.Clear();allowHost=false;
    Put(a,13);await Both(host,guest);
    Check(order.IsEmpty&&Store.Same(b.Load(id),Make(13)),"manual client selection with host listening needs no import dialog");
    Check(File.Exists(Path.Combine(b.Data,"Backups",id,Store.Hash(Make(12))+".json")),"client backup before silent update");
    allowHost=true;Transfer.Remember(a,host,false);
    Put(b,40);await Both(host,guest);Check(order.IsEmpty&&Store.Same(a.Load(id),Make(40)),"manual selection also updates a known profile without host prompt");
    Put(a,60);await Both(host,guest);Check(Store.Same(b.Load(id),Make(60)),"host to solo");
    Check(File.Exists(Path.Combine(b.Data,"Backups",id,Store.Hash(Make(40))+".json")),"backup present");
    connectedId=id;raidId=id;Put(a,61);
    await Both(host,guest,true,"pull");
    Check(Store.Same(b.Load(id),Make(60)),"no in-raid checkpoint");
    raidId="";
    await Both(host,guest,false,"pull");
    Check(Store.Same(b.Load(id),Make(61)),"connected menu checkpoint");
    var saved=Transfer.Last(b,guest);
    await Both(host,guest,false,"pull");
    Check(saved==Transfer.Last(b,guest),"unchanged checkpoint produces no new receipt");
    string BackupFile(Store disk,byte[] content,string folder="Backups")=>
        Path.Combine(disk.Data,folder,id,Store.Hash(content)+".json");
    bool Archived(Store disk,byte[] data)=>File.Exists(BackupFile(disk,data));
    byte[] MoveItem(int slot){
        var node=System.Text.Json.Nodes.JsonNode.Parse(Make(61))!;
        node["characters"]!["pmc"]!["Inventory"]!["items"]![0]!["slotId"]="cell"+slot;
        return JsonSerializer.SerializeToUtf8Bytes(node);
    }
    Check(a.Policy.MajorOnly&&b.Policy.MajorOnly&&a.Policy.Days==0&&b.Policy.Days==0,"default backup policy");
    Check(Archived(a,Make(61))&&Archived(b,Make(61)),"XP gain creates a major backup");
    Store.Atomic(a.FileOf(id),MoveItem(1));await Both(host,guest,false,"pull");
    Check(Store.Same(b.Load(id),MoveItem(1))&&!Archived(a,MoveItem(1))&&!Archived(b,MoveItem(1)),"menu edits update current files only");
    Store.Atomic(a.FileOf(id),MoveItem(2));a.ConfirmRaid(id);
    Check(Archived(a,MoveItem(2)),"host retains a raid before a client connects");
    await Both(host,guest,false,"pull");
    Check(Archived(b,MoveItem(2))&&!Archived(b,MoveItem(1))&&Transfer.Last(b,guest)?.Raid==a.RaidOf(id),"no-XP raid archived on client without extra menu copy");
    Store.Atomic(a.FileOf(id),MoveItem(3));await Both(host,guest,false,"pull");
    Check(!Archived(b,MoveItem(3))&&!Archived(a,MoveItem(3)),"raid stamp consumed once");
    b.Policy=new(false);
    Store.Atomic(a.FileOf(id),MoveItem(4));await Both(host,guest,false,"pull");
    Check(Archived(b,MoveItem(4))&&!Archived(a,MoveItem(4)),"client can archive every change without changing host policy");
    b.Policy=new();a.Policy=new(false);
    Store.Atomic(a.FileOf(id),MoveItem(5));await Both(host,guest,false,"pull");
    Check(!Archived(b,MoveItem(5))&&Archived(a,MoveItem(5)),"host can independently archive all changes");
    a.Policy=new();a.ConfirmRaid(id);await Both(host,guest,false,"pull");
    Check(Archived(b,MoveItem(5))&&Transfer.Last(b,guest)?.Raid==a.RaidOf(id),"unchanged result with a new raid stamp acknowledged");
    Put(b,62);
    await Both(host,guest,true,"pull");
    Check(Store.Same(a.Load(id),MoveItem(5)),"read-only session cannot upload");
    Put(a,63);
    await Both(host,guest,true,"pull");
    Check(Store.Same(a.Load(id),Make(63))&&Store.Same(b.Load(id),Make(62)),"divergence during play preserved");
    connectedId="";
    order.Clear();Put(a,70);Put(b,80);await Both(host,guest,true);
    Check(Store.Same(a.Load(id),Make(70))&&Store.Same(b.Load(id),Make(80))&&
          new[]{a,b}.All(store=>new[]{70,80}.All(xp=>File.Exists(Path.Combine(store.Data,"Conflicts",id,Store.Hash(Make(xp))+".json")))),"conflict preserved on both sides");
    Check(order.IsEmpty,"no import prompt during a conflict");
    b.Apply(id,Make(80),Make(70));await Both(host,guest);
    Check(Transfer.Last(a,host)!.Hash==Store.Hash(Make(70)),"recovery after manual choice");
    Check(Store.Same(offline,a.Load(clone)),"unrelated save unchanged");
    Check(Transfer.Compare("a","b",null,null)==Direction.Conflict,"unrelated first saves");
    Check(Transfer.Compare("a",null,"a","a")==Direction.Conflict,"deletion not propagated");
    Check(Transfer.Compare("a","a","a","b")==Direction.Same,"interrupted confirmation retry");
    var partial=new MemoryStream(new byte[]{0,0,0,4,0});
    try{await Transfer.Read<Ack>(partial,default);throw new Exception("bad partial");}catch(EndOfStreamException){Check(true,"truncated frame rejected");}
    byte[] WithReset(int xp,int reset)
    {
        var node=System.Text.Json.Nodes.JsonNode.Parse(Make(xp))!;
        node["characters"]!["pmc"]!["battlePassDocumentLimitData"]=JsonSerializer.SerializeToNode(new {entry=new{nextResetTime=reset,used=1}});
        return JsonSerializer.SerializeToUtf8Bytes(node);
    }
    string IdleSnapshot(int tick,int health=70,int fuel=30){
        var node=System.Text.Json.Nodes.JsonNode.Parse(WithReset(70,tick))!;
        var pmc=node["characters"]!["pmc"]!;
        pmc["Health"]=JsonSerializer.SerializeToNode(new {UpdateTime=tick,Current=health});
        pmc["Hideout"]=JsonSerializer.SerializeToNode(new {sptUpdateLastRunTimestamp=tick,Fuel=fuel});
        return Transfer.Progress(JsonSerializer.SerializeToUtf8Bytes(node));
    }
    Check(IdleSnapshot(1)==IdleSnapshot(61),"idle host clock updates are not progress");
    Check(IdleSnapshot(1)!=IdleSnapshot(61,69),"health changes still count");
    Check(IdleSnapshot(1)!=IdleSnapshot(61,70,29),"hideout changes still count");
    var dayOne=WithReset(70,1);
    var dayTwo=WithReset(70,2);
    Store.Atomic(a.FileOf(id),dayOne);Store.Atomic(b.FileOf(id),dayTwo);
    order.Clear();await Both(host,guest);
    Check(order.IsEmpty&&Store.Same(a.Load(id),dayOne)&&Store.Same(b.Load(id),dayTwo)&&Transfer.Last(a,host)!.Action=="Already in sync","timer-only change keeps both originals");
    Store.Atomic(b.FileOf(id),WithReset(95,3));await Both(host,guest);
    Check(Store.Same(a.Load(id),WithReset(95,3)),"game progress still syncs with new reset time");
    var privateFlag=Path.Combine(a.Data,"private",id);Store.Atomic(privateFlag,[]);order.Clear();
    await Both(host,guest,true);Check(order.IsEmpty&&Transfer.MenuFor(a,host).Length==0,"a private marker blocks even a known profile ID");
    Check(Transfer.Compare(null,"a",null,null)==Direction.ToHost,"client can bring a new local character");
    Check(Transfer.Compare(null,"a","a","a")==Direction.Conflict,"host deletion never auto-restored");
    Check(Transfer.Compare(null,null,null,null)==Direction.Conflict,"missing profiles blocked");
    File.Delete(privateFlag);
    string second=NewId(),otherScav=NewId();
    var extra=System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(Make(27))
        .Replace(id,second).Replace(sid,otherScav).Replace(fixture,"player"+second[..5]).Replace("1200001","1200002"));
    Store.Atomic(b.FileOf(second),extra,true);
    var first=a.Load(id);
    Task<string> PickLocal(Card[] menu,CancellationToken token){
        if(menu.Length!=1||menu[0].Id!=id)throw new Exception("Unexpected menu");
        return Task.FromResult(second);
    }
    order.Clear();allowHost=false;
    await Both(host,guest,true,pick:PickLocal);
    var h2=host with {Id=second};var g2=guest with {Id=second};
    Check(order.SequenceEqual(new[]{"host"})&&a.Load(second)==null&&Store.Same(a.Load(id),first),"new client save declined without affecting the first profile");
    allowHost=true;order.Clear();secondActive=second;joinDuringPrompt=true;
    await Both(h2,g2,true,pick:PickLocal);
    Check(order.SequenceEqual(new[]{"host"})&&a.Load(second)==null&&Transfer.Last(a,h2)==null,"joining during approval prevents creation and receipt");
    connectedId="";joinDuringPrompt=false;order.Clear();
    await Both(h2,g2,pick:PickLocal);
    Check(order.SequenceEqual(new[]{"host"})&&Store.Same(a.Load(second),extra)&&Transfer.MenuFor(a,h2).Any(x=>x.Id==second),"client chooses local profile, host imports only that save");
    Check(Store.Same(a.Load(id),first)&&Store.Same(b.Load(id),first)&&!Transfer.Remembered(a,h2),"switching preserves prior save and does not inherit AutoSync");
    order.Clear();
    await Both(h2,g2,pick:(cards,ct)=>Task.FromResult(id));
    Check(order.IsEmpty&&Store.Same(a.Load(second),extra)&&Transfer.Last(a,host)!.Action=="Already in sync","switch back to the existing host profile");
    order.Clear();reviews=0;
    var statePath=Transfer.ReceiptPath(host);
    File.Move(Path.Combine(a.Data,statePath),Path.Combine(a.Data,"old-receipt.json"));
    File.Move(Path.Combine(b.Data,Transfer.ReceiptPath(guest)),Path.Combine(b.Data,"old-receipt.json"));
    Put(a,120);Put(b,180);
    File.SetLastWriteTimeUtc(b.FileOf(id),DateTime.UtcNow.AddDays(-3));
    await Both(host,guest,true);
    Check(reviews==1&&order.IsEmpty&&Store.Same(a.Load(id),Make(120))&&Store.Same(b.Load(id),Make(180)),"no baseline and newer host clock: cancel preserves both");
    resolution=Direction.ToHost;allowHost=false;
    await Both(host,guest,true);
    Check(reviews==2&&order.SequenceEqual(new[]{"host"})&&Store.Same(a.Load(id),Make(120))&&Store.Same(b.Load(id),Make(180)),"client choice requires host approval, refusal preserves saves");
    order.Clear();allowHost=true;await Both(host,guest);
    Check(reviews==3&&order.SequenceEqual(new[]{"host"})&&Store.Same(a.Load(id),Make(180)),"client version accepted by host despite older timestamp");
    order.Clear();Put(a,222);Put(b,234);
    Transfer.Remember(b,guest,true);
    await Both(host,guest,true,"auto");
    Check(reviews==3&&order.IsEmpty&&Store.Same(a.Load(id),Make(222))&&Store.Same(b.Load(id),Make(234)),"AutoSync never chooses between diverged saves");
    resolution=Direction.ToGuest;
    await Both(host,guest);
    Check(reviews==4&&order.IsEmpty&&Store.Same(b.Load(id),Make(222)),"explicit host choice downloads without second prompt");
    resolution=Direction.Conflict;
    Put(a,210);await Both(host,guest,true);
    Check(reviews==5&&warned&&Store.Same(b.Load(id),Make(222)),"lower host XP requires review");
    Put(a,250);File.SetLastWriteTimeUtc(a.FileOf(id),DateTime.UtcNow.AddDays(-4));await Both(host,guest,true);
    Check(reviews==6&&warned&&Store.Same(b.Load(id),Make(222)),"host file predating its own baseline requires review");
    Put(a,270);await Both(host,guest);
    Check(reviews==6&&Store.Same(b.Load(id),Make(270)),"unambiguous new progress syncs");
    File.SetLastWriteTimeUtc(b.FileOf(id),DateTime.UtcNow.AddDays(6));
    var touched=File.GetLastWriteTimeUtc(b.FileOf(id));await Both(host,guest);
    Check(reviews==6&&File.GetLastWriteTimeUtc(b.FileOf(id))==touched,"clock-only differences never replace the client file");
    var alt=WithReset(270,7);Store.Atomic(a.FileOf(id),alt);await Both(host,guest);
    Put(a,270);await Both(host,guest,true);
    Check(warned&&reviews==7&&Store.Same(b.Load(id),alt),"known old host save with same XP and new date requires review");
    Store.Atomic(a.FileOf(id),alt);await Both(host,guest);
    first=a.Load(id);
    Reject(()=>b.BuildCopy(id,"bad/alias",first!),"invalid alias rejected");
    Reject(()=>b.BuildCopy(id,fixture,first!),"same alias rejected");
    var alias="coop"+NewId()[..6];
    var branch=b.BuildCopy(id,alias,first!);
    var metaCopy=Store.Parse(branch.Data,branch.Id);
    Check(metaCopy.Name==alias&&metaCopy.Username==alias&&metaCopy.Id!=id&&metaCopy.Scav!=sid&&metaCopy.Account!=1200001,"separate co-op identity uses chosen name");
    b.Apply(branch.Id,null,branch.Data);
    order.Clear();allowHost=true;
    await Both(host,guest,pick:(cards,ct)=>Task.FromResult(branch.Id));
    Check(order.SequenceEqual(new[]{"host"})&&Store.Same(a.Load(branch.Id),branch.Data),"host approval only for the named copy");
    Check(Store.Same(b.Load(id),first)&&Store.Same(a.Load(id),first),"both originals preserved after sending a copy");
    Check(Transfer.MenuFor(a,Peers.Current(a)!).Any(c=>c.Id==branch.Id&&c.Name==alias),"host lists the alias for future sync");
    // A second client is a different TLS identity on a different local address.
    var other=new Store(Path.Combine(scratch.FullName,"three"),Role.Client);
    using var thirdIdentity=Transfer.Identity(other);
    var client2=guest with {Local="127.0.0.2",Id=""};
    var host2=host with {Remote=client2.Local,Id="",Pin=Transfer.Pin(thirdIdentity)};
    var firstPeer=Peers.Current(a)!;
    Peers.Add(a,host2);Peers.Add(other,client2);
    Reject(()=>Peers.Add(a,host2 with {Remote="127.0.0.3"}),"no duplicate client fingerprint");
    Reject(()=>Peers.Add(a,host2 with {Pin=new string('E',64)}),"no duplicate client IP");
    Check(Peers.All(new Store(a.Root,Role.Host)).Length==2&&Peers.Current(a)==firstPeer,"two paired clients persist");
    Check(Transfer.MenuFor(a,host2).Select(x=>x.Id).Order().SequenceEqual(Transfer.MenuFor(a,firstPeer).Select(x=>x.Id).Order()),"both clients see all eligible host characters");
    Check(Transfer.Last(a,host2 with {Id=id})==null&&Transfer.Last(a,host)!=null,"a new client has no inherited baseline");
    async Task Multi(Store clientStore,string chosen,bool fail=false){
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var aa=Transfer.Connect(a,Peers.Current(a)!,"listen",TimeSpan.FromSeconds(6),cts.Token,Accept);
        var bb=Transfer.Connect(clientStore,Peers.Current(clientStore)!,"once",TimeSpan.FromSeconds(6),cts.Token,Release,
            choose:(menu,ct)=>Task.FromResult(chosen),resolve:ReviewSaves);
        try{await Task.WhenAll(aa,bb);}catch when(fail&&!aa.IsCompletedSuccessfully&&!bb.IsCompletedSuccessfully){return;}
        if(fail)throw new Exception("Expected two rejections.");
    }
    await Multi(other,id);
    host2=host2 with {Id=id};
    Check(Store.Same(a.Load(id),other.Load(id))&&Peers.Current(a)==host2,"listener uses the connecting client, not the last client");
    Check(Peers.All(a).Contains(firstPeer)&&Peers.Current(b)!.Id==branch.Id,"first selection preserved");
    var before2=Transfer.Last(a,host2);
    var before1=Transfer.Last(a,host);
    Check(before1!=null&&before2!=null&&before1.Peer!=before2.Peer&&Transfer.ReceiptPath(host)!=Transfer.ReceiptPath(host2),"same ID has independent receipts");
    Put(b,390);order.Clear();await Multi(b,id);
    Check(order.IsEmpty&&Store.Same(a.Load(id),Make(390))&&Transfer.Last(a,host2)==before2,"first client import keeps the second baseline");
    Put(other,450);resolution=Direction.Conflict;var initialReviews=reviews;
    await Multi(other,id,true);
    Check(reviews==initialReviews+1&&Store.Same(a.Load(id),Make(390))&&Store.Same(other.Load(id),Make(450)),"independent changes on two clients require comparison");
    resolution=Direction.ToGuest;await Multi(other,id);
    Check(Store.Same(other.Load(id),Make(390))&&Store.Same(b.Load(id),Make(390)),"second client explicitly takes host version");
    Store.Atomic(privateFlag,[]);
    Check(Transfer.MenuFor(a,host).All(x=>x.Id!=id)&&Transfer.MenuFor(a,host2).All(x=>x.Id!=id),"private copy hidden from both clients");
    await Multi(b,id,true);
    Peers.Remove(a,host2);
    Check(!Peers.Known(a,host2)&&Peers.Current(a)==host&&Transfer.MenuFor(a,host2).Length==0,"removed client loses access");
    File.Delete(privateFlag);
    await Multi(b,id);
    Check(Store.Same(a.Load(id),b.Load(id)),"remaining client keeps working");
    Peers.Remove(a,host);Check(Peers.Current(a)==null&&!Peers.All(a).Any(),"removing last client cannot resurrect old pairing");
    var ticks=new MenuTimer();
    Check(!ticks.Due(10,5)&&!ticks.Due(309.99,5)&&ticks.Due(310,5),"default menu interval is five minutes");
    Check(!ticks.Due(369,1)&&ticks.Due(370,1),"interval changes apply without restarting");
    Check(!ticks.Due(9000,0),"zero stops periodic saves");
    ticks.InRaid();ticks.InRaid();
    Check(ticks.Due(9001,0)&&!ticks.Due(9002,0)&&!ticks.Due(9003,5),"returning from a raid triggers one immediate check");
    var cleanup=new Store(Path.Combine(scratch.FullName,"retention"),Role.Host);
    var now=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
    void Age(int xp,int days,string folder="Backups"){
        cleanup.Archive(id,Make(xp),folder);
        File.SetLastWriteTimeUtc(BackupFile(cleanup,Make(xp),folder),now.AddDays(-days));
    }
    Age(101,45);Age(102,30);Age(103,1);Age(104,60,"Conflicts");
    var foreign=Path.Combine(cleanup.Data,"Backups",id,"unrelated.json");
    File.WriteAllText(foreign,"foreign");File.SetLastWriteTimeUtc(foreign,now.AddDays(-60));
    var invalid=BackupFile(cleanup,Make(105));
    File.WriteAllBytes(invalid,Make(106));File.SetLastWriteTimeUtc(invalid,now.AddDays(-60));
    Put(cleanup,107);
    Check(cleanup.Prune(id,now)==0&&Archived(cleanup,Make(101)),"automatic deletion disabled by default");
    cleanup.Policy=new(true,30);
    Check(cleanup.Prune(id,now)==1&&!Archived(cleanup,Make(101))&&Archived(cleanup,Make(102))&&Archived(cleanup,Make(103)),"only strictly older backups expire");
    Check(cleanup.Prune(id,now.AddDays(90))==1&&Archived(cleanup,Make(103)),"always retain latest valid recovery point");
    Check(File.Exists(foreign)&&File.Exists(invalid)&&File.Exists(BackupFile(cleanup,Make(104),"Conflicts"))&&Store.Same(cleanup.Load(id),Make(107)),"conflicts, unverified files and active save untouched");
    var timer=new TestClock();
    var locks=new LogoutWindow(timer);
    const string ok="""{"err":0,"data":{"status":"ok"}}""";
    bool Blocked()=>locks.Blocked(id,123,true,false,false);
    Check(Blocked(),"unconfirmed disconnect retains SPT inactivity lock");
    locks.Confirm(id,123,ok);
    timer.Advance(9999);Check(Blocked(),"confirmed logout still blocked before ten seconds");
    timer.Advance(1);Check(!Blocked(),"confirmed logout eligible at ten seconds");
    Check(locks.Blocked(id,123,true,true,false),"connection overrides logout");
    Check(locks.Blocked(id,123,true,false,true),"raid overrides logout");
    locks.Confirm(id,123,ok);timer.Advance(10000);
    Check(locks.Blocked(id,124,true,false,false)&&Blocked(),"subsequent activity invalidates logout");
    foreach(var bad in new[]{"{}", "bad", """{"err":1,"data":{"status":"ok"}}"""}){
        locks.Confirm(id,123,bad);timer.Advance(10000);Check(Blocked(),"invalid logout never shortens activity lock");
    }
    Check(!locks.Blocked(id,123,false,false,false),"inactive after normal fallback");

    var lab=new Store(Path.Combine(scratch.FullName,"invite"),Role.Host);
    var gamedisk=new Store(Path.Combine(scratch.FullName,"game"),Role.Client);
    var codes=new BrowserAccess(lab,timer);
    string localIp="127.0.0.1",remoteIp="127.0.0.2";
    string Issue()=>codes.Generate(localIp).Digits;
    string pinCode=Issue(); Check(pinCode.Length==6&&pinCode.All(char.IsAsciiDigit),"six decimal digits");
    timer.Advance(300001);Reject(()=>codes.Redeem(pinCode),"five-minute expiry");
    pinCode=Issue();string wrong=pinCode=="000000"?"111111":"000000";
    for(int k=0;k<5;k++)Reject(()=>codes.Redeem(wrong),"wrong pinCode rejected");
    Reject(()=>codes.Redeem(pinCode),"five misses expire pinCode globally");
    pinCode=Issue();
    var browser=codes.Redeem(pinCode);Reject(()=>codes.Redeem(pinCode),"no pinCode replay");
    var browser2=codes.Redeem(Issue());
    Check(codes.Check(browser).Key!=codes.Check(browser2).Key,"independent browsers");
    var withoutId=LaunchKey.Parse(codes.Issue(browser,false),localIp);
    Check(!codes.Claim(localIp,remoteIp,withoutId.Token,new string('C',64),id),"missing launcher character cannot pair");
    Put(lab,23);
    var privateId=lab.Clone(id,"local"+NewId()[..5]);
    var privateLink=LaunchKey.Parse(codes.Issue(browser,false),localIp);
    Check(!codes.Claim(localIp,remoteIp,privateLink.Token,new string('C',64),privateId),"private launcher character cannot pair");
    Check(!File.Exists(Path.Combine(lab.Data,"shares.json")),"pairing needs no selection file");
    var link=codes.Issue(browser,true);
    Reject(()=>LaunchKey.Parse(link,remoteIp),"wrong host");
    Check(typeof(LaunchKey).GetProperty("Id")==null,"game link contains no profile ID");
    var firstKey=LaunchKey.Parse(link,localIp);
    timer.Advance(600001);
    Check(!codes.Claim(localIp,remoteIp,firstKey.Token,NewId(),id),"expired game link");
    var superseded=LaunchKey.Parse(codes.Issue(browser,false),localIp);
    Check(!superseded.Auto,"manual sync choice preserved in clipboard link");
    var lk=LaunchKey.Parse(codes.Issue(browser,true),localIp);
    Check(lk.Auto,"AutoSync choice preserved in clipboard link");
    Check(!codes.Claim(localIp,remoteIp,superseded.Token,lk.Pin,id),"new clipboard link replaces previous link");
    using(var listener7=new TcpListener(IPAddress.Loopback,0)){
        listener7.Start();
        using var limit7=new CancellationTokenSource(20000);
        var serve=Task.Run(async()=>{
            using var incoming=await listener7.AcceptTcpClientAsync(limit7.Token);
            await GameLink.Enroll(incoming,lab,(cap,pin,activeId)=>codes.Claim(localIp,remoteIp,cap,pin,activeId),limit7.Token);
        });
        await Task.WhenAll(serve,GameLink.Join(gamedisk,lk,id,remoteIp,limit7.Token,((IPEndPoint)listener7.LocalEndpoint).Port));
    }
    using(var ident=Transfer.Identity(gamedisk))
        Check(codes.Check(browser).GamePin==Transfer.Pin(ident)&&Peers.Current(gamedisk)?.Pin==lk.Pin,"TLS pinned for both devices");
    Check(!codes.Claim(localIp,remoteIp,lk.Token,lk.Pin,id),"game link single use");
    Reject(()=>codes.Issue(browser,true),"already linked device needs no new link");
    Check(new BrowserAccess(lab,timer).Check(browser).GamePin!=null,"pairing persists across restarts");
    codes.Revoke(codes.Check(browser).Key);
    Reject(()=>codes.Check(browser),"revoked browser blocked");
    Check(Peers.Current(lab)==null&&codes.Check(browser2).GamePin==null&&lab.Character(id)!=null,"linked game revoked, other browser retains access");
    codes.Revoke(codes.Check(browser2).Key);
    Check(codes.Devices.Length==0&&!File.Exists(Path.Combine(lab.Data,"shares.json")),"last device removed without selection file");
    var ha=new Store(Path.Combine(scratch.FullName,"switchA"),Role.Host);
    var ca=new Store(ha.Root,Role.Client);
    var hb=new Store(Path.Combine(scratch.FullName,"switchB"),Role.Host);
    var cb=new Store(hb.Root,Role.Client);
    Put(ha,500);
    using var ia=Transfer.Identity(ha);
    using var ib=Transfer.Identity(hb);
    var ab=new Pair(true,id,Transfer.Pin(ib),localIp,remoteIp,port);
    var ba=new Pair(false,id,Transfer.Pin(ia),remoteIp,localIp,port);
    Peers.Add(ha,ab);Peers.Add(cb,ba);
    Check(Peers.Current(ca)==null&&new BrowserAccess(hb,timer).Address==null,"no cross-role pairing");
    Check(new BrowserAccess(hb,timer).Generate(remoteIp).Digits.Length==6,"client can set up hosting");
    using(var lease=ha.Lock())Reject(()=>{using var collision=ca.Lock();},"shared server lock");
    async Task Exchange(Store source,Store target){
        var timeout=TimeSpan.FromSeconds(7);
        await Task.WhenAll(Transfer.Connect(source,Peers.Current(source)!,"listen",timeout,default,Accept),
            Transfer.Connect(target,Peers.Current(target)!,"once",timeout,default,Release));
    }
    await Exchange(ha,cb);
    Check(Store.Same(cb.Load(id),Make(500)),"A hosts B");
    var revHost=ba with {Host=true};var revClient=ab with {Host=false};
    Peers.Add(hb,revHost);Peers.Add(ca,revClient);
    Check(Transfer.Last(hb,revHost)==null&&Transfer.Last(ca,revClient)==null,"separate reverse baselines");
    await Exchange(hb,ca);
    Put(hb,501);await Exchange(hb,ca);
    Check(Store.Same(ca.Load(id),Make(501)),"B hosts A after switch");
    await Exchange(ha,cb);
    Check(Peers.Current(new Store(ha.Root,Role.Host))==ab&&Peers.Current(new Store(hb.Root,Role.Client))==ba&&Store.Same(cb.Load(id),Make(501)),"original roles restored");
    Peers.Remove(hb,revHost);
    Check(Peers.Current(cb)==ba&&Peers.Current(hb)==null,"revocation isolated");
    var legacyHost=new Store(Path.Combine(scratch.FullName,"oldHost"),Role.Host);
    legacyHost.Write("pair.json",ab);
    var legacyGuest=new Store(legacyHost.Root,Role.Client);
    Peers.Add(legacyGuest,revClient);
    Check(Peers.Current(legacyHost)==ab&&Peers.Current(legacyGuest)==revClient,"legacy host retained");
    Check(!Peers.RemoteGame(IPAddress.Loopback)&&!Peers.RemoteGame(IPAddress.Parse(remoteIp))&&Peers.RemoteGame(IPAddress.Parse("192.0.2.123")),"skip own server");
    var oldReceipt=new Receipt(id,"old",DateTimeOffset.UtcNow,"legacy",ab.Pin);
    legacyHost.Write("state/"+id+".json",oldReceipt);
    Check(Transfer.Last(legacyHost,ab)==oldReceipt&&Transfer.Last(legacyGuest,revClient)==null,"legacy baseline stays on host");
    legacyGuest.Write(Transfer.ReceiptPath(legacyGuest,revClient),oldReceipt with {Hash="new"});
    Check(Transfer.Last(legacyHost,ab)==oldReceipt&&Transfer.Last(legacyGuest,revClient)?.Hash=="new","reverse sync preserves legacy baseline");
    foreach(var address in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().SelectMany(n=>n.GetIPProperties().UnicastAddresses).Select(u=>u.Address).Where(x=>x.AddressFamily==AddressFamily.InterNetwork))
        Check(!Peers.RemoteGame(address),"skip local adapter");
    Console.WriteLine("PASS");
}finally{scratch.Delete(true);}
sealed class TestClock:TimeProvider{
    long now;
    public override DateTimeOffset GetUtcNow()=>DateTimeOffset.UnixEpoch.AddMilliseconds(now);
    public override long TimestampFrequency=>1000;
    public override long GetTimestamp()=>now;
    public void Advance(long ms)=>now+=ms;
}
