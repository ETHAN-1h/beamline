using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Beamline
{
    // Sends pixel data over Art-Net, sACN (E1.31) or DDP.
    public class Output : IDisposable
    {
        UdpClient udp;
        readonly byte[] cid = Guid.NewGuid().ToByteArray();
        readonly byte[] seqs = new byte[65536];
        byte ddpSeq = 1;
        string ipCacheKey = null;
        IPAddress defaultIp;
        Dictionary<int, IPAddress> overrides = new Dictionary<int, IPAddress>();
        readonly byte[] buf = new byte[1600];

        public long PacketsSent;
        public string LastError = "";

        public Output()
        {
            udp = new UdpClient(AddressFamily.InterNetwork);
            udp.EnableBroadcast = true;
            udp.Client.SendBufferSize = 1 << 20;
        }

        void ParseIps(PatchSettings p)
        {
            string key = p.TargetIP + "|" + p.UniverseIPs;
            if (key == ipCacheKey) return;
            ipCacheKey = key;
            defaultIp = null;
            IPAddress a;
            if (IPAddress.TryParse((p.TargetIP ?? "").Trim(), out a)) defaultIp = a;
            overrides = new Dictionary<int, IPAddress>();
            foreach (string part in (p.UniverseIPs ?? "").Split(new[] { ';', ',', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] kv = part.Split('=');
                int u;
                if (kv.Length == 2 && int.TryParse(kv[0].Trim(), out u) && IPAddress.TryParse(kv[1].Trim(), out a))
                    overrides[u] = a;
            }
        }

        public void BeginFrame() { LastError = ""; }

        // One full DMX universe (512 channels) over Art-Net or sACN
        public void SendDmx(PatchSettings p, int uni, byte[] data)
        {
            ParseIps(p);
            try
            {
                if (p.Protocol == Protocol.sACN) SendSacn(uni, data, 0, 512);
                else SendArtNet(uni, data, 0, 512);
            }
            catch (Exception ex) { LastError = ex.Message; }
        }

        // Pixel data straight to a DDP device (e.g. WLED)
        public void SendDdp(string ipText, byte[] data, int length)
        {
            IPAddress ip;
            if (!IPAddress.TryParse((ipText ?? "").Trim(), out ip)) { LastError = "No DDP IP"; return; }
            try { SendDdp(ip, data, length); }
            catch (Exception ex) { LastError = ex.Message; }
        }

        IPAddress Dest(int universe)
        {
            IPAddress a;
            if (overrides.TryGetValue(universe, out a)) return a;
            return defaultIp;
        }

        void SendArtNet(int uni, byte[] data, int off, int len)
        {
            IPAddress ip = Dest(uni);
            if (ip == null) { LastError = "No target IP"; return; }
            int dlen = len + (len & 1);
            if (dlen < 2) dlen = 2;
            byte[] b = buf;
            Array.Clear(b, 0, 18 + dlen);
            Encoding.ASCII.GetBytes("Art-Net", 0, 7, b, 0);
            b[8] = 0x00; b[9] = 0x50;            // OpDmx (little endian)
            b[10] = 0; b[11] = 14;               // protocol version
            byte s = (byte)(seqs[uni & 0xFFFF] + 1); if (s == 0) s = 1; seqs[uni & 0xFFFF] = s;
            b[12] = s; b[13] = 0;
            b[14] = (byte)(uni & 0xFF); b[15] = (byte)((uni >> 8) & 0x7F);
            b[16] = (byte)(dlen >> 8); b[17] = (byte)(dlen & 0xFF);
            Buffer.BlockCopy(data, off, b, 18, len);
            udp.Send(b, 18 + dlen, new IPEndPoint(ip, 6454));
            PacketsSent++;
        }

        static readonly byte[] AcnId = Encoding.ASCII.GetBytes("ASC-E1.17\0\0\0");
        static readonly byte[] SrcName = Encoding.ASCII.GetBytes("Beamline");

        void SendSacn(int uni, byte[] data, int off, int len)
        {
            if (uni < 1) uni = 1;
            IPAddress ip = Dest(uni);
            if (ip == null) // multicast when no target IP is given
                ip = new IPAddress(new byte[] { 239, 255, (byte)(uni >> 8), (byte)(uni & 0xFF) });
            int total = 126 + len;
            byte[] b = buf;
            Array.Clear(b, 0, total);
            b[1] = 0x10;                                       // preamble size
            Buffer.BlockCopy(AcnId, 0, b, 4, 12);
            W16(b, 16, 0x7000 | (total - 16));
            b[21] = 0x04;                                      // root vector
            Buffer.BlockCopy(cid, 0, b, 22, 16);
            W16(b, 38, 0x7000 | (total - 38));
            b[43] = 0x02;                                      // framing vector
            Buffer.BlockCopy(SrcName, 0, b, 44, SrcName.Length);
            b[108] = 100;                                      // priority
            byte s = (byte)(seqs[uni & 0xFFFF] + 1); seqs[uni & 0xFFFF] = s;
            b[111] = s;
            W16(b, 113, uni);
            W16(b, 115, 0x7000 | (total - 115));
            b[117] = 0x02; b[118] = 0xA1;
            W16(b, 119, 0); W16(b, 121, 1);
            W16(b, 123, len + 1);
            b[125] = 0;                                        // DMX start code
            Buffer.BlockCopy(data, off, b, 126, len);
            udp.Send(b, total, new IPEndPoint(ip, 5568));
            PacketsSent++;
        }

        void SendDdp(IPAddress ip, byte[] data, int length)
        {
            var ep = new IPEndPoint(ip, 4048);
            const int chunk = 1440;
            ddpSeq = (byte)(ddpSeq % 15 + 1);
            for (int off = 0; off < length; off += chunk)
            {
                int len = Math.Min(chunk, length - off);
                bool last = off + len >= length;
                byte[] b = buf;
                b[0] = (byte)(0x40 | (last ? 0x01 : 0x00));     // version 1, push on last
                b[1] = ddpSeq;
                b[2] = 0x0B;                                     // RGB, 8 bit
                b[3] = 0x01;                                     // display id
                b[4] = (byte)(off >> 24); b[5] = (byte)(off >> 16); b[6] = (byte)(off >> 8); b[7] = (byte)off;
                b[8] = (byte)(len >> 8); b[9] = (byte)len;
                Buffer.BlockCopy(data, off, b, 10, len);
                udp.Send(b, 10 + len, ep);
                PacketsSent++;
            }
        }

        static void W16(byte[] b, int i, int v) { b[i] = (byte)(v >> 8); b[i + 1] = (byte)(v & 0xFF); }

        public void Dispose() { try { udp.Close(); } catch { } }
    }
}
