using System.Buffers.Binary;
using System.Text;
// Static container fixtures exercise validation, not speech recognition or acoustic quality.
internal static class AudioFixture
{
    internal static byte[] Ogg(double seconds=1)
    {
        var pages=new List<byte>();
        byte[] head=[.."OpusHead"u8.ToArray(),1,1,0,0,0x80,0xbb,0,0,0,0,0];
        void Page(byte[] body,uint sequence,ulong granule,byte flags) {
            var h=new byte[28];"OggS"u8.CopyTo(h);h[5]=flags;BinaryPrimitives.WriteUInt64LittleEndian(h.AsSpan(6),granule);BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(14),1);BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(18),sequence);h[26]=1;h[27]=(byte)body.Length;pages.AddRange(h);pages.AddRange(body);
        }
        Page(head,0,0,2);Page([0xf8,0xff,0xfe],1,(ulong)(seconds*48000),4);return pages.ToArray();
    }
    internal static byte[] Webm() {
        byte[] Element(byte[] id,byte[] body)=>[..id,(byte)(0x80|body.Length),..body];
        var header=Element([0x1a,0x45,0xdf,0xa3],Element([0x42,0x82],"webm"u8.ToArray()));
        var track=Element([0x16,0x54,0xae,0x6b],Element([0xae],[..Element([0x83],[2]),..Element([0x86],"A_OPUS"u8.ToArray())]));
        var cluster=Element([0x1f,0x43,0xb6,0x75],[..Element([0xe7],[0]),..Element([0xa3],[0x81,0,0,0x80,0xf8,0xff,0xfe]),..Element([0xa3],[0x81,0x03,0xe8,0x80,0xf8,0xff,0xfe])]);
        return [..header,..Element([0x18,0x53,0x80,0x67],[..track,..cluster])];
    }
    internal static byte[] Mp4() {
        byte[] Box(string type,byte[] body){var bytes=new byte[body.Length+8];BinaryPrimitives.WriteUInt32BigEndian(bytes,(uint)bytes.Length);Encoding.ASCII.GetBytes(type).CopyTo(bytes,4);body.CopyTo(bytes,8);return bytes;}
        var mdhd=new byte[24];BinaryPrimitives.WriteUInt32BigEndian(mdhd.AsSpan(12),48000);BinaryPrimitives.WriteUInt32BigEndian(mdhd.AsSpan(16),48000);
        var hdlr=new byte[16];"soun"u8.CopyTo(hdlr.AsSpan(8));
        return [..Box("ftyp","isom0000"u8.ToArray()),..Box("moov",Box("trak",Box("mdia",[..Box("mdhd",mdhd),..Box("hdlr",hdlr)]))),..Box("mdat",[1,2,3])];
    }
}
