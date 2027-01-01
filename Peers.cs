namespace ProfileSync;

internal record BrowserDevice(string Key,string Local,string? GamePin=null);
internal record BrowserRegistry(BrowserDevice[] Devices);
internal record ClientList(Pair[] Clients);

// Registry changes use a short per-store lock. A client pairs with a
// single host. A host keeps the most recently selected client first.
internal static class Peers
{
    internal static bool RemoteGame(System.Net.IPAddress address){
        if(System.Net.IPAddress.IsLoopback(address)||address.Equals(System.Net.IPAddress.Any))return false;
        return !System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(n=>n.GetIPProperties().UnicastAddresses).Any(x=>x.Address.Equals(address));
    }
    internal static Pair[] All(Store store){
        lock(store.Registry)return AllLocked(store);
    }
    static Pair[] AllLocked(Store store){
        // A server only trusts inbound clients. A game only uses its outbound host.
        if(store.Mode==Role.Client){
            var outbound=store.Read<Pair>(ClientFile(store));
            if(outbound?.Host==true)throw new InvalidDataException("Invalid client pairing.");
            return outbound==null?[]:[outbound];
        }
        var registry=store.Read<ClientList>("clients.json");
        if(registry==null)return store.Read<Pair>("pair.json") is {Host:true} legacy?[legacy]:[];
        var rows=registry.Clients;
        if(rows==null||rows.Any(p=>p==null||!p.Host||p.Local!=rows[0].Local||p.Port!=rows[0].Port||
           p.Pin.Length!=64||!p.Pin.All(Uri.IsHexDigit))||
           rows.Select(p=>p.Pin).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=rows.Length||
           rows.Select(p=>p.Remote).Distinct().Count()!=rows.Length)
            throw new InvalidDataException("Invalid client list. Check the pairing settings.");
        return rows;
    }
    // Never overwrite an old, single-client host registry.
    internal static string ClientFile(Store store)=>
        store.Read<Pair>("pair.json") is {Host:true}?"outbound.json":"pair.json";
    internal static Pair? Current(Store store)=>All(store).FirstOrDefault();
    // The last selected character is display state, not the identity of a host connection.
    static bool Matches(Pair row,Pair requested)=>requested.Host?(row with {Id=requested.Id})==requested:row==requested;
    internal static bool Known(Store store,Pair p)=>All(store).Any(row=>Matches(row,p));
    internal static void Add(Store store,Pair next){
        lock(store.Registry)AddLocked(store,next);
    }
    static void AddLocked(Store store,Pair next){
        if(next.Host!=(store.Mode==Role.Host))throw new InvalidOperationException("Wrong pairing role.");
        var rows=All(store);
        if(next.Pin.Length!=64||!next.Pin.All(Uri.IsHexDigit))throw new InvalidDataException("Invalid certificate fingerprint.");
        if(!next.Host){
            if(rows.Length!=0)
                throw new InvalidOperationException("This installation already has a role.");
            store.Write(ClientFile(store),next);
            return;
        }
        if(rows.Any(p=>!p.Host||p.Local!=next.Local||p.Port!=next.Port))
            throw new InvalidOperationException("Host address or role mismatch.");
        if(rows.Any(p=>p.Remote==next.Remote||p.Pin.Equals(next.Pin,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("This client address or certificate is already paired.");
        store.Write("clients.json",new ClientList([..rows,next]));
    }
    internal static void Remove(Store store,Pair target){
        lock(store.Registry)RemoveLocked(store,target);
    }
    static void RemoveLocked(Store store,Pair target){
        var rows=All(store);
        if(!target.Host||!rows.Any(row=>Matches(row,target)))throw new InvalidOperationException("Refresh the client list.");
        var keep=rows.Where(p=>!Matches(p,target)).ToArray();
        store.Write("clients.json",new ClientList(keep));
    }
    internal static Pair Select(Store store,Pair p,string id){
        lock(store.Registry)return SelectLocked(store,p,id);
    }
    static Pair SelectLocked(Store store,Pair p,string id){
        var rows=All(store);
        if(!rows.Any(row=>Matches(row,p)))throw new InvalidOperationException("Pairing changed. Refresh first.");
        var next=p with {Id=Store.Id(id)};
        if(p.Host)store.Write("clients.json",new ClientList([next,..rows.Where(row=>row.Pin!=p.Pin)]));
        else store.Write(ClientFile(store),next);
        return next;
    }
    internal static string Key(Pair p){
        if(p.Pin.Length!=64||!p.Pin.All(Uri.IsHexDigit))throw new InvalidDataException("Invalid client identity.");
        return p.Pin.ToUpperInvariant();
    }
}
