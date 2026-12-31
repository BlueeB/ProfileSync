using System.Net;
using System.Net.Sockets;

namespace ProfileSync;

internal static class Pairing{
    internal const int Port=22093;
    internal static IPAddress Address(string value){
        if(!IPAddress.TryParse(value,out var a)||a.AddressFamily!=AddressFamily.InterNetwork||
           a.ToString()!=value||a.GetAddressBytes()[0] is 0 or >=224)
            throw new InvalidDataException("Choose a single reachable IPv4 address.");
        return a;
    }
    internal static string Code(Store store,string ip,bool host){
        using var cert=Transfer.Identity(store);
        return $"{Address(ip)}|{Transfer.Pin(cert)}|{(host?"H":"C")}";
    }
    internal static Pair Parse(Store store,string local,bool host,string code){
        var parts=code.Trim().Split('|');
        if(parts.Length!=3||parts[2]!=(host?"C":"H")||parts[1].Length!=64||!parts[1].All(Uri.IsHexDigit))
            throw new InvalidDataException("Invalid pairing code or role.");
        var ip=Address(parts[0]);
        if(ip.Equals(Address(local))||IPAddress.IsLoopback(ip)!=IPAddress.IsLoopback(Address(local)))
            throw new InvalidDataException("Check the network and device addresses.");
        using var cert=Transfer.Identity(store);
        if(Transfer.Pin(cert).Equals(parts[1],StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Same identity on both PCs.");
        return new Pair(host,"",parts[1].ToUpperInvariant(),local,parts[0],Port);
    }
}
