using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;

namespace ProfileSync;

// SPT 5.0.1 only. Fail closed if its save-lock implementation changes.
internal sealed class LiveImport(SaveServer saves,JsonUtil serializer,Store store)
{
    ConcurrentDictionary<MongoId,T> Map<T>(string name) =>
        typeof(SaveServer).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance)?.GetValue(saves)
        as ConcurrentDictionary<MongoId,T> ?? throw new InvalidOperationException("Unsupported SPT save implementation.");
    internal async Task Replace(string id,byte[]? expected,byte[] incoming,Action guard)
    {
        MongoId key=Store.Id(id);
        var profile=Store.Parse(incoming,id);
        var parsed=serializer.Deserialize<SptProfile>(Encoding.UTF8.GetString(incoming));
        if(parsed?.ProfileInfo?.ProfileId?.ToString()!=id||parsed.CharacterData?.PmcData?.Info==null)
            throw new InvalidDataException("SPT could not load this save.");
        var locks=Map<SemaphoreSlim>("saveLocks");
        var profiles=Map<SptProfile>("profiles");
        var cache=Map<string>("saveMd5");
        var saveLock=locks.GetOrAdd(key,_=>new SemaphoreSlim(1,1));
        if(!await saveLock.WaitAsync(TimeSpan.FromSeconds(10)))throw new IOException("SPT is saving. Please try again.");
        try{
            guard();
            profiles.TryGetValue(key,out var old);
            if((expected==null)!=(old==null))throw new IOException("Disk and SPT profile list disagree.");
            if(old!=null){
                var oldData=Store.Parse(expected!,id);
                if(oldData.Scav!=profile.Scav||oldData.Account!=profile.Account)throw new InvalidDataException("Account mismatch.");
            }
            if(!Store.Same(store.Load(id),expected))throw new IOException("The profile changed during the operation.");
            store.Apply(id,expected,incoming);
            try{
                await saves.LoadProfileAsync(key,CancellationToken.None);
                if(!profiles.TryGetValue(key,out var loaded)||ReferenceEquals(loaded,old)||saves.IsProfileInvalidOrUnloadable(key)||
                   loaded.ProfileInfo?.ProfileId?.ToString()!=id||loaded.CharacterData?.PmcData?.Info?.Experience!=profile.XP||
                   !Store.Same(store.Load(id),incoming))throw new IOException("SPT could not verify the new profile.");
                guard();
                cache.TryRemove(key,out _);
            }catch{
                if(old!=null)profiles[key]=old;else profiles.TryRemove(key,out _);
                cache.TryRemove(key,out _);
                if(expected!=null)Store.Atomic(store.FileOf(id),expected);
                else if(File.Exists(store.FileOf(id)))File.Move(store.FileOf(id),Path.Combine(store.Data,"rejected-"+Guid.NewGuid().ToString("N")+".json"));
                throw;
            }
        }finally{saveLock.Release();}
    }
}

