using System.Collections.Concurrent;
using System.Text.Json;

namespace ProfileSync;

internal sealed class LogoutWindow(TimeProvider clock)
{
    readonly ConcurrentDictionary<string,(long Start,long? Activity)> saved=new();

    internal void Forget(string id)=>saved.TryRemove(id,out _);

    internal void Confirm(string id,long? activity,string? result){
        Forget(id);
        if(string.IsNullOrEmpty(result))return;
        try{
            using var doc=JsonDocument.Parse(result);
            var body=doc.RootElement;
            if(body.ValueKind==JsonValueKind.Object&&body.TryGetProperty("err",out var err)&&
               err.ValueKind==JsonValueKind.Number&&err.TryGetInt32(out int code)&&code==0&&
               body.TryGetProperty("data",out var data)&&data.ValueKind==JsonValueKind.Object&&
               data.TryGetProperty("status",out var status)&&status.ValueEquals("ok"))
                saved[id]=(clock.GetTimestamp(),activity);
        }catch(Exception e)when(e is JsonException or InvalidOperationException){ }
    }

    internal bool Blocked(string id,long? activity,bool recent,bool connected,bool raid){
        if(!saved.TryGetValue(id,out var mark))return connected||raid||recent;
        var elapsed=clock.GetElapsedTime(mark.Start);
        if(raid||activity!=mark.Activity||elapsed>=TimeSpan.FromMinutes(1)){
            saved.TryRemove(new(id,mark));
            return connected||raid||recent;
        }
        return connected||elapsed<TimeSpan.FromSeconds(10);
    }
}
