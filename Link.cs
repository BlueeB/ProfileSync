using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace ProfileSync;

// A local clipboard hand-off is only read after the player presses Connect in-game.
// No private key leaves its owner. The one-use link pairs devices. The game supplies its current launcher ID inside TLS.
internal record LaunchKey(string Host,string Pin,string Token,bool Auto){
    internal const string Prefix="ProfileSync76:";
    public string Encode()=>Prefix+Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(this));
    public static LaunchKey Parse(string raw,string host){
        if(raw is null||raw.Length>2048||!raw.StartsWith(Prefix,StringComparison.Ordinal))
            throw new InvalidDataException("Click Copy game link in ProfileSync Client first.");
        var k=JsonSerializer.Deserialize<LaunchKey>(Convert.FromBase64String(raw[Prefix.Length..]));
        if(k==null||k.Host!=host||k.Pin is not {Length:64}||!k.Pin.All(Uri.IsHexDigit)||
           k.Token is not {Length:64}||!k.Token.All(Uri.IsHexDigit))
            throw new InvalidDataException("Invalid game link or wrong host. Copy a new game link from the selected host.");
        return k;
    }
}
internal static class GameLink{
    static readonly SslApplicationProtocol Protocol=new("profilesync-link-76");
    internal static async Task Join(Store disk,LaunchKey key,string id,string local,CancellationToken cancel,int port=Pairing.Port,bool reconnect=false){
        Store.Id(id);
        if(disk.IsPrivate(id))throw new InvalidDataException("This is a private offline character. Select a co-op character in the launcher.");
        var prior=Peers.Current(disk);
        if(prior!=null){
            if(!reconnect||prior.Host||prior.Remote!=key.Host||prior.Local!=local||prior.Port!=port)
                throw new InvalidOperationException("The saved pairing belongs to another connection.");
            if(prior.Pin!=key.Pin)
                throw new InvalidDataException("Host identity changed. Verify the host with its administrator before resetting the pairing.");
        }
        var host=Pairing.Address(key.Host);
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        var ct=limit.Token;
        using var cert=Transfer.Identity(disk);
        using var client=new TcpClient(new IPEndPoint(Pairing.Address(local),0));
        await client.ConnectAsync(host,port,ct);
        using var ssl=new SslStream(client.GetStream(),false,(_,c,_,_)=>c is X509Certificate2 x &&
            Transfer.Pin(x)==key.Pin&&x.NotBefore<=DateTime.Now&&x.NotAfter>DateTime.Now);
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{
            TargetHost="ProfileSync",ClientCertificates=new X509CertificateCollection{cert},ApplicationProtocols=[Protocol],
            EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13,AllowRenegotiation=false},ct);
        if(!ssl.IsMutuallyAuthenticated||ssl.NegotiatedApplicationProtocol!=Protocol)throw new AuthenticationException();
        await ssl.WriteAsync(Convert.FromHexString(key.Token),ct);
        await ssl.WriteAsync(Convert.FromHexString(id),ct);
        var ok=new byte[1];await ssl.ReadExactlyAsync(ok,ct);
        if(ok[0]!=1)throw new InvalidDataException("Link rejected. Choose a valid host character and copy a fresh game link in Initial Setup.");
        // A server-side revocation leaves the client's local record behind.
        // Re-select only after the pinned host accepts a fresh one-use grant.
        if(prior==null)Peers.Add(disk,new(false,id,key.Pin,local,key.Host,port));
        else Peers.Select(disk,prior,id);
    }

    // Only the enrollment protocol is available here. Never enter transfer code with an unpaired peer.
    internal static async Task Enroll(TcpClient client,Store disk,Func<string,string,string,bool> claim,CancellationToken cancel){
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        var ct=limit.Token;
        using var identity=Transfer.Identity(disk);
        using var ssl=new SslStream(client.GetStream(),false,(_,c,_,_)=>c is X509Certificate2 x &&
            x.NotBefore<=DateTime.Now&&x.NotAfter>DateTime.Now&&Transfer.Pin(x)!=Transfer.Pin(identity));
        await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions{
            ServerCertificate=identity,ClientCertificateRequired=true,ApplicationProtocols=[Protocol],
            EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13,AllowRenegotiation=false},ct);
        if(!ssl.IsMutuallyAuthenticated||ssl.NegotiatedApplicationProtocol!=Protocol||ssl.RemoteCertificate==null)
            throw new AuthenticationException();
        var token=new byte[32];await ssl.ReadExactlyAsync(token,ct);
        var selected=new byte[12];await ssl.ReadExactlyAsync(selected,ct);
        bool paired=claim(Convert.ToHexString(token),Transfer.Pin(ssl.RemoteCertificate),Convert.ToHexString(selected).ToLowerInvariant());
        await ssl.WriteAsync(new byte[]{paired?(byte)1:(byte)0},ct);
    }
}
