using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MotionAI
{
    // The standard ClientWebSocket remains the verified path. On Unity Mono some
    // ClientWebSocket implementations ignore their certificate callback. Use a
    // socket-local SslStream only for an explicitly opted-out WSS connection.
    internal static class EngineWebSocket
    {
        internal static async Task<WebSocket> ConnectAsync(Uri uri,string token,bool verify,CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if(uri.Scheme!="ws"&&uri.Scheme!="wss")throw new ArgumentException("Invalid WebSocket scheme");
            if(!string.IsNullOrEmpty(token))foreach(char c in token)if(c<33||c>126)throw new ArgumentException("Invalid Bearer token characters");
            try
            {
                if(uri.Scheme=="wss"&&!verify)return await ConnectDevelopmentAsync(uri,token,ct).ConfigureAwait(false);
                var ws=new ClientWebSocket();
                try{if(!string.IsNullOrEmpty(token))ws.Options.SetRequestHeader("Authorization","Bearer "+token);await ws.ConnectAsync(uri,ct).ConfigureAwait(false);return ws;}
                catch{ws.Dispose();throw;}
            }
            catch(Exception e)when(ct.IsCancellationRequested){throw new OperationCanceledException("WebSocket connection cancelled",e,ct);}
            catch(Exception e){throw new IOException("WebSocket "+uri.AbsoluteUri+" (TLS verification "+(verify?"ON":"OFF")+"): "+Describe(e),e);}
        }
        internal static string Describe(Exception e)
        {
            var s=new StringBuilder();for(;e!=null;e=e.InnerException){if(s.Length>0)s.Append(" -> ");s.Append(e.GetType().Name).Append(": ").Append(e.Message);}return s.ToString();
        }
        static async Task<WebSocket> ConnectDevelopmentAsync(Uri uri,string token,CancellationToken ct)
        {
            var tcp=new TcpClient();Stream stream=null;WebSocket ws=null;
            try
            {
                // Cancellation closes the socket even on older Mono APIs without
                // cancellation-aware ConnectAsync / AuthenticateAsClientAsync.
                using(ct.Register(()=>{try{tcp.Close();}catch{}}))
                {
                    await tcp.ConnectAsync(uri.DnsSafeHost,uri.Port).ConfigureAwait(false);ct.ThrowIfCancellationRequested();
                    tcp.NoDelay=true;
                    stream=tcp.GetStream();
                    var tls=new SslStream(stream,false,(sender,cert,chain,errors)=>true);
                    stream=tls;
                    await tls.AuthenticateAsClientAsync(uri.DnsSafeHost).ConfigureAwait(false);ct.ThrowIfCancellationRequested();
                    var nonce=new byte[16];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(nonce);
                    string key=Convert.ToBase64String(nonce);
                    string request="GET "+uri.PathAndQuery+" HTTP/1.1\r\nHost: "+uri.Authority+"\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: "+key+"\r\nSec-WebSocket-Version: 13\r\n";
                    if(!string.IsNullOrEmpty(token))request+="Authorization: Bearer "+token+"\r\n";
                    var bytes=Encoding.ASCII.GetBytes(request+"\r\n");
                    await stream.WriteAsync(bytes,0,bytes.Length,ct).ConfigureAwait(false);
                    await stream.FlushAsync(ct).ConfigureAwait(false);
                    // Do not read past the HTTP header into the first WS frame.
                    // SslStream buffers TLS records internally.
                    var header=await ReadHeaderAsync(stream,ct).ConfigureAwait(false);
                    ValidateUpgrade(header,key);
                    ws=WebSocket.CreateFromStream(stream,false,null,TimeSpan.FromSeconds(20));
                    ct.ThrowIfCancellationRequested();
                }
                ct.ThrowIfCancellationRequested();return ws; // WebSocket owns stream, which owns the TCP socket.
            }
            catch{ws?.Dispose();stream?.Dispose();tcp.Close();throw;}
        }
        static async Task<string> ReadHeaderAsync(Stream stream,CancellationToken ct)
        {
            var one=new byte[1];var data=new byte[16384];int n=0;
            while(n<data.Length)
            {
                if(await stream.ReadAsync(one,0,1,ct).ConfigureAwait(false)==0)throw new IOException("Server closed before WebSocket upgrade");
                data[n++]=one[0];
                if(n>=4&&data[n-4]==13&&data[n-3]==10&&data[n-2]==13&&data[n-1]==10)return Encoding.ASCII.GetString(data,0,n);
            }
            throw new IOException("WebSocket upgrade header too large");
        }
        internal static void ValidateUpgrade(string header,string key)
        {
            var lines=header.Split(new[]{"\r\n"},StringSplitOptions.None);
            var status=lines[0].Split(' ');
            if(status.Length<2||status[0]!="HTTP/1.1"||status[1]!="101")throw new IOException("WebSocket upgrade rejected: "+lines[0]);
            var fields=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            for(int i=1;i<lines.Length&&lines[i].Length>0;i++)
            {
                int colon=lines[i].IndexOf(':');if(colon<=0)throw new IOException("Malformed WebSocket upgrade header");
                string name=lines[i].Substring(0,colon),value=lines[i].Substring(colon+1).Trim();
                if(fields.TryGetValue(name,out var previous))value=previous+","+value;fields[name]=value;
            }
            bool Has(string name,string value)=>fields.TryGetValue(name,out var list)&&Array.Exists(list.Split(','),v=>string.Equals(v.Trim(),value,StringComparison.OrdinalIgnoreCase));
            string expected;using(var sha=SHA1.Create())expected=Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(key+"258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            if(!Has("Upgrade","websocket")||!Has("Connection","Upgrade")||!fields.TryGetValue("Sec-WebSocket-Accept",out var accept)||accept!=expected)throw new IOException("Invalid WebSocket upgrade response");
            if(fields.ContainsKey("Sec-WebSocket-Extensions")||fields.ContainsKey("Sec-WebSocket-Protocol"))throw new IOException("Unexpected WebSocket extension or subprotocol");
        }
    }
}
