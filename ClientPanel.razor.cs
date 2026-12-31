using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using System.Text.Json;

namespace ProfileSync;

public partial class ClientPanel{
    static readonly Lazy<string> ModuleUrl=new(()=>{
        using var js=typeof(ClientPanel).Assembly.GetManifestResourceStream("ProfileSync.Browser.js")!;
        using var mem=new MemoryStream(); js.CopyTo(mem);
        return "data:text/javascript;base64,"+Convert.ToBase64String(mem.ToArray());
    });
    bool restored,justLinked,linkedAuto,manualCopied;
    enum Step { Decide, Import, Link }
    Step step;
    bool Paired=>device?.GamePin!=null;
    void CompleteLink(){
        justLinked=true;
        linkedAuto=auto;
        manualCopied=false;
        message="";error=false;
    }
    // A clipboard link can be consumed minutes later. Check its actual server record,
    // never infer success from a clipboard write.
    async Task WatchManual(CancellationTokenSource run){
        try{
            for(int i=0;i<300;i++){
                await Task.Delay(2000,run.Token);
                if(run!=link)return;
                Guard();
                if(Paired){CompleteLink();return;}
            }
            manualCopied=false;
            message="Link expired. Check the game before copying a new link.";error=true;
        }catch(OperationCanceledException){}
        catch{
            error=true;message="Pairing changed. Request a new code if the host removed your device.";
            if(!life.IsCancellationRequested&&device==null)StateHasChanged();
        }finally{
            if(run==link){
                link=null;
                if(!life.IsCancellationRequested)StateHasChanged();
            }
            run.Dispose();
        }
    }
    readonly CancellationTokenSource life=new();
    IJSObjectReference? module;
    BrowserDevice? device;
    string digits="",token="",message="",copyName="";
    bool working,error,auto=true,copy;
    Profile? chosen,review,previous;
    byte[]? incoming;
    string? reviewedHash;
    CancellationTokenSource? active;
    protected override async Task OnAfterRenderAsync(bool first){
        if(first){
            await Run(async()=>{
                module=await JS.InvokeAsync<IJSObjectReference>("import",ModuleUrl.Value);
                try{token=await module.InvokeAsync<string>("restore");}catch(JSException){token="";}
                if(token.Length>0)Guard();
            });
            restored=true;StateHasChanged();_=WatchAccess();
        }else if(module!=null&&device!=null&&step==Step.Import&&review==null){
            try{await module.InvokeVoidAsync("init");}catch(JSDisconnectedException){}
        }
    }
    CancellationTokenSource? link;
    void StopLink(){
        var run=link;
        link=null;
        run?.Cancel();
    }
    void Guard(){
        life.Token.ThrowIfCancellationRequested();
        if(!Hub.WebAllowed)throw new InvalidOperationException("The host must enable SIC authentication.");
        try{device=Hub.Web.Check(token);}
        catch{device=null;token="";Clear();throw;}
    }
    async Task WatchAccess(){
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(5));
        try{
            while(await timer.WaitForNextTickAsync(life.Token)){
                if(device==null||working||link!=null)continue;
                try{
                    bool wasPaired=Paired;
                    Guard();
                    if(!wasPaired&&Paired){Clear();StateHasChanged();}
                }catch(InvalidOperationException e){
                    message=e.Message;error=true;StateHasChanged();
                }catch(Exception){
                    message="Cannot verify pairing. Refresh this page.";error=true;StateHasChanged();
                }
            }
        }catch(OperationCanceledException){}
    }
    async Task Run(Func<Task> work){
        if(working)return;
        working=true;message="";error=false;
        try{await work();}
        catch(OperationCanceledException){error=true;message="Cancelled. Refresh before retrying.";}
        catch(Exception e){
            error=true;
            message=e switch{
                JSDisconnectedException=>"Connection lost. Reload this page.",
                JSException=>"Select a valid character and allow browser storage. Reload if necessary.",
                InvalidDataException or ProfileInUse=>e.Message,
                InvalidOperationException when e.TargetSite?.DeclaringType?.Assembly==typeof(ClientPanel).Assembly=>e.Message,
                _=>"Unable to complete this request. Check the file and host status, then refresh."
            };
        }finally{working=false;}
    }
    Task Key(KeyboardEventArgs ev)=>ev.Key=="Enter"&&digits.Length==6?Connect():Task.CompletedTask;
    Task Connect()=>Run(async()=>{
        if(!Hub.WebAllowed)throw new InvalidOperationException("Host web authentication is required.");
        var code=digits;digits="";
        token=Hub.Web.Redeem(code);
        Hub.LastEvent="Browser paired · "+Hub.Web.Check(token).Key[..6];
        Clear();Guard();
        message="";
        try{await module!.InvokeVoidAsync("remember",token);}
        catch(JSException){message="Paired for this tab. Allow site storage to remember this browser.";}
    });
    void Clear(){StopLink();step=Step.Decide;justLinked=manualCopied=false;chosen=review=previous=null;reviewedHash=null;incoming=null;copyName="";copy=false;auto=true;}
    void Back(){
        if(working){active?.Cancel();return;}
        Clear();message="";error=false;
    }
    void ChooseImport(){Back();step=Step.Import;}
    void SkipImport(){Back();step=Step.Link;}
    Task SelectHost(string id)=>Run(()=>{
        Guard();Hub.Web.RequireCharacter(id);
        var p=Store.Parse(Hub.Store.Load(id)!,id);
        Clear();chosen=p;
        return Task.CompletedTask;
    });
    Task CopyLink()=>Run(async()=>{
        Guard();
        if(Paired||(step!=Step.Link&&chosen==null))return;
        StopLink();manualCopied=false;
        var value=Hub.Web.Issue(token,auto);
        if(!await module!.InvokeAsync<bool>("copy",value))
            throw new InvalidOperationException("Allow clipboard access for this site and try again.");
        message="Game link copied. Start your character in the launcher and choose Connect from clipboard in the game.";
        manualCopied=true;link=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        _=WatchManual(link);
    });
    Task Review()=>Run(async()=>{
        Guard();
        var makeCopy=copy;var name=copyName.Trim();
        if(makeCopy&&!System.Text.RegularExpressions.Regex.IsMatch(name,@"\A[A-Za-z0-9_]{3,15}\z"))
            throw new InvalidDataException("Use 3–15 letters, digits or underscores for the new character.");
        message="Reading the selected save…";
        await using var file=await module!.InvokeAsync<IJSStreamReference>("chosen",makeCopy?name:"");
        if(file.Length is <1 or >Store.Limit)throw new InvalidDataException("Choose a JSON profile up to 12 MiB.");
        using var cutoff=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        cutoff.CancelAfter(TimeSpan.FromMinutes(2));
        await using var reader=await file.OpenReadStreamAsync(Store.Limit,cutoff.Token);
        var data=new byte[(int)file.Length];await reader.ReadExactlyAsync(data,cutoff.Token);
        Guard();
        using var doc=JsonDocument.Parse(data,new JsonDocumentOptions{AllowDuplicateProperties=false});
        var id=Store.Id(doc.RootElement.GetProperty("info").GetProperty("id").GetString());
        var store=Hub.Store;

        var candidate=Store.Parse(data,id);
        if(makeCopy&&(candidate.Username!=name||candidate.Name!=name||File.Exists(store.FileOf(id))))
            throw new InvalidDataException("This copy is not unique. Choose another name.");
        Hub.Idle(id);
        if(File.Exists(Path.Combine(store.Data,"private",id)))throw new InvalidOperationException("This profile is private.");
        var disk=store.Load(id);
        Profile? prior=null;
        if(disk!=null){
            Hub.Web.RequireCharacter(id);
            prior=Store.Parse(disk,id);
            if(prior.Scav!=candidate.Scav||prior.Account!=candidate.Account)
                throw new InvalidDataException("Account mismatch. Use a separate co-op copy.");
            if(Transfer.Progress(disk)==Transfer.Progress(data)){
                Clear();chosen=prior;message="Already in sync. No host files changed.";return;
            }
        }
        store.CheckUnique(candidate);
        incoming=data;previous=prior;review=candidate;reviewedHash=disk==null?null:Transfer.Progress(disk);
        message="No files have been replaced.";
    });
    Task Send()=>Run(async()=>{
        Guard();
        var item=review!;var bytes=incoming!;
        string id=item.Id;string? expected=reviewedHash;
        var store=Hub.Store;
        var client=device!;
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        active=cancel;
        try{
            using var turn=new Store.Turn(store);
            message="Waiting for this character…";StateHasChanged();
            var grant=turn.Join(id);
            async Task CheckTab(){
                using var expiry=CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
                expiry.CancelAfter(TimeSpan.FromSeconds(8));
                if(!await module!.InvokeAsync<bool>("online",expiry.Token,Array.Empty<object?>()))
                    throw new OperationCanceledException();
            }
            while(!grant.IsCompleted){
                await Task.WhenAny(grant,Task.Delay(3000,cancel.Token));
                if(!grant.IsCompleted)await CheckTab();
            }
            await grant;await CheckTab();
            void GuardRequest(){
                cancel.Token.ThrowIfCancellationRequested();
                if(!Hub.WebAllowed||Hub.Web.Check(token).Key!=client.Key)throw new InvalidOperationException("Pairing changed.");
                if(expected!=null)Hub.Web.RequireCharacter(id);
                if(File.Exists(Path.Combine(store.Data,"private",id)))throw new InvalidOperationException("Private profile.");
                Hub.Idle(id);
            }
            GuardRequest();
            var before=store.Load(id);
            if((before==null?null:Transfer.Progress(before))!=expected)
                throw new InvalidOperationException("Host save changed. Cancel and compare again.");
            var pc=new Pair(true,id,client.Key,client.Local,"Browser "+client.Key[..6],Pairing.Port);
            message="Waiting for approval in ProfileSync Host…";StateHasChanged();
            var answer=Hub.Approve(pc,new ImportPrompt("web",item.Name,item.Level,item.XP,expected!=null),cancel.Token,GuardRequest);
            try{
                while(!answer.IsCompleted){
                    await Task.WhenAny(answer,Task.Delay(3000,cancel.Token));
                    if(!answer.IsCompleted)await CheckTab();
                }
            }catch{
                cancel.Cancel();
                try{await answer;}catch(OperationCanceledException){}
                throw;
            }
            if(!await answer)
                throw new InvalidOperationException("Import declined or timed out. No save replaced.");
            await CheckTab();GuardRequest();
            if(before!=null){
                await Hub.Flush(id,cancel.Token);
                GuardRequest();before=store.Load(id);
                if(before==null||Transfer.Progress(before)!=expected)
                    throw new InvalidOperationException("Host progress changed. Compare again.");
                store.Archive(id,before,"Conflicts");store.Archive(id,bytes,"Conflicts");
            }
            // Once the live replacement begins, a closed tab cannot interrupt its commit or rollback.
            void CommitGuard(){
                if(!Hub.WebAllowed||Hub.Web.Check(token).Key!=client.Key)throw new InvalidOperationException("Pairing changed.");
                if(store.IsPrivate(id))throw new InvalidOperationException("Private profile.");
                if(expected!=null)Hub.Web.RequireCharacter(id);
                Hub.Idle(id);
            }
            await Hub.Live.Replace(id,before,bytes,CommitGuard);
            if(expected==null){
                lock(store.Registry){
                    if(!Store.Same(store.Load(id),bytes))throw new IOException("Host changed during import.");
                    CommitGuard();
                }
            }
            Hub.LastEvent="Imported · "+item.Name+" · …"+id[^6..];
            Clear();chosen=item;message="Host import verified. Your local file was not changed.";
        }finally{active=null;}
    });
    public async ValueTask DisposeAsync(){
        StopLink();life.Cancel();Clear();
        if(module!=null)try{await module.DisposeAsync();}catch(JSDisconnectedException){}
    }
}
