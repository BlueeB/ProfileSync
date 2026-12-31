using System.Security.Cryptography;
using System.Text;

namespace ProfileSync;


internal record Invitation(string Digits,string Local,DateTimeOffset Until);
internal record Grant(string Browser,string Local,DateTimeOffset Until);
internal sealed class BrowserAccess(Store store,TimeProvider clock){
    const string FileName="browsers.json";
    Invitation? invite;
    int attempts;
    readonly Dictionary<string,Grant> grants=new();
    DateTimeOffset Now=>clock.GetUtcNow();
    static string Secret()=>Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    static string Digest(string token)=>Store.Hash(Encoding.UTF8.GetBytes(token));
    public BrowserDevice[] Devices {get{lock(store.Registry)return store.Read<BrowserRegistry>(FileName)?.Devices??[];}}
    public string? Address=>Peers.Current(store)?.Local??Devices.FirstOrDefault()?.Local;
    public Invitation? Current {get{lock(store.Registry)return invite?.Until>Now?invite:null;}}
    public Invitation Generate(string local){
        lock(store.Registry){
            Pairing.Address(local);
            if(Address is {} fixedIp&&fixedIp!=local)throw new InvalidOperationException("Use the existing host address.");
            if(Peers.Current(store) is {Host:false})throw new InvalidOperationException("Wrong device role.");
            using var cert=Transfer.Identity(store);
            attempts=0;
            return invite=new(RandomNumberGenerator.GetInt32(1_000_000).ToString("D6",System.Globalization.CultureInfo.InvariantCulture),local,Now.AddMinutes(5));
        }
    }
    public void Cancel(){lock(store.Registry)invite=null;}
    public string Redeem(string digits){
        lock(store.Registry){
            if(Current is not {} active||digits==null||digits.Length!=6||!digits.All(char.IsAsciiDigit))
                throw new InvalidOperationException("Invalid or expired code. Ask the host for a new code.");
            if(++attempts>=5)invite=null;
            if(!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(active.Digits),Encoding.ASCII.GetBytes(digits)))
                throw new InvalidOperationException("Invalid or expired code. Ask the host to check the code.");
            invite=null;
            var token=Secret();
            store.Write(FileName,new BrowserRegistry([..Devices,new(Digest(token),active.Local)]));
            return token;
        }
    }
    public BrowserDevice Check(string token){
        if(token is not {Length:64})throw new InvalidOperationException("Pair this browser first.");
        var key=Digest(token);
        return Devices.FirstOrDefault(d=>d.Key==key)??throw new InvalidOperationException("The host removed this pairing. Ask for a new six-digit code, then choose your existing host character.");
    }
    public void Revoke(string key){
        lock(store.Registry){
            var devices=Devices;
            var found=devices.Single(d=>d.Key==key);
            foreach(var k in grants.Where(p=>p.Value.Browser==key).Select(p=>p.Key).ToArray())grants.Remove(k);
            store.Write(FileName,new BrowserRegistry(devices.Where(d=>d.Key!=key).ToArray()));
            if(Peers.All(store).FirstOrDefault(p=>p.Pin==found.GamePin) is {} p)Peers.Remove(store,p);
        }
    }
    public string Issue(string token,bool auto){
        lock(store.Registry){
            var device=Check(token);
            if(device.GamePin!=null)throw new InvalidOperationException("Game already linked.");
            foreach(var k in grants.Where(p=>p.Value.Browser==device.Key||p.Value.Until<=Now).Select(p=>p.Key).ToArray())grants.Remove(k);
            using var cert=Transfer.Identity(store);
            var code=Secret();
            grants[Digest(code)]=new(device.Key,device.Local,Now.AddMinutes(10));
            return new LaunchKey(device.Local,Transfer.Pin(cert),code,auto).Encode();
        }
    }
    public bool CanEnroll {get{lock(store.Registry)return grants.Values.Any(g=>g.Until>Now);}}
    public bool Claim(string local,string remote,string code,string fingerprint,string id){
        lock(store.Registry){
            if(!grants.TryGetValue(Digest(code),out var grant)||grant.Until<=Now||grant.Local!=local)return false;
            grants.Remove(Digest(code));
            var devices=Devices;
            if(!devices.Any(d=>d.Key==grant.Browser&&d.GamePin==null))return false;
            if(store.Character(id)==null)return false;
            var pair=new Pair(true,id,fingerprint,local,remote,Pairing.Port);
            Peers.Add(store,pair);
            try{store.Write(FileName,new BrowserRegistry(devices.Select(d=>d.Key==grant.Browser?d with{GamePin=fingerprint}:d).ToArray()));}
            catch{Peers.Remove(store,pair);throw;}
            return true;
        }
    }
    public void RequireCharacter(string id){
        if(store.Character(id)==null)
            throw new InvalidOperationException("This character is unavailable. Check the SPT Launcher and try again.");
    }
}