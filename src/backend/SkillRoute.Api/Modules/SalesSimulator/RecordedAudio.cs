using System.Buffers.Binary;
using System.Text;
using SkillRoute.Api.Modules.AiIntegration;
namespace SkillRoute.Api.Modules.SalesSimulator;

// A bounded container inspection, not an audio decoder. No temp files or external processes.
internal static class RecordedAudio
{
    internal static readonly string[] MimeTypes=["audio/webm;codecs=opus","audio/ogg;codecs=opus","audio/mp4"];
    internal static AudioInput Validate(byte[] bytes,string? mime,string fileName,SpeechOptions limits)
    {
        if(bytes.Length==0)throw Error("empty_audio");
        if(bytes.Length>limits.MaxAudioBytes)throw new SimulationError(413,"audio_too_large","Audio exceeds the byte limit.");
        var type=mime?.Split(';')[0].Trim().ToLowerInvariant();var ext=Path.GetExtension(fileName).ToLowerInvariant();
        try {
            var seconds=type switch {
                "audio/webm" when ext==".webm"=>Webm(bytes),
                "audio/ogg" when ext==".ogg"=>Ogg(bytes),
                "audio/mp4" when ext is ".mp4" or ".m4a"=>Mp4(bytes),
                _=>throw new SimulationError(415,"unsupported_audio","Use WebM/Opus, Ogg/Opus or MP4 audio.")
            };
            if(!double.IsFinite(seconds) || seconds<limits.MinSeconds || seconds>limits.MaxSeconds+.1)throw Error("audio_duration");
            return new(bytes,type!,type=="audio/mp4"?".mp4":ext);
        } catch(Exception e) when(e is ArgumentOutOfRangeException or OverflowException or IndexOutOfRangeException) {throw Error();}
    }
    private static double Webm(ReadOnlySpan<byte> data)
    {
        if(data.Length<8 || BinaryPrimitives.ReadUInt32BigEndian(data)!=0x1a45dfa3)throw Error();
        var state=new WebmState();WalkWebm(data,state,0,0);
        if(!state.Webm || !state.Opus || state.AudioTracks!=1 || state.OtherTrack || !state.Packet)throw Error();
        return state.End;
    }
    private sealed class WebmState { internal bool Webm,Opus,Packet,OtherTrack;internal int AudioTracks;internal double Scale=.001,End; }
    private static void WalkWebm(ReadOnlySpan<byte> data,WebmState s,int depth,double cluster)
    {
        if(depth>12)throw Error();
        for(var p=0;p<data.Length;) {
            var id=Vint(data,ref p,true,out _);var n=Vint(data,ref p,false,out var unknown);
            if(unknown && id is not (0x18538067 or 0x1f43b675))throw Error();
            var size=unknown?data.Length-p:checked((int)n);if(size<0 || size>data.Length-p)throw Error();
            var body=data.Slice(p,size);p+=size;
            switch(id) {
                case 0x4282:s.Webm=Encoding.ASCII.GetString(body)=="webm";break;
                case 0x2ad7b1:s.Scale=UInt(body)/1_000_000_000d;if(s.Scale<=0 || s.Scale>1)throw Error();break;
                case 0x83:if(UInt(body)==2)s.AudioTracks++;else s.OtherTrack=true;break;
                case 0x86:s.Opus|=Encoding.ASCII.GetString(body)=="A_OPUS";break;
                case 0xe7:cluster=UInt(body);break;
                case 0xa3:case 0xa1:
                    var at=0;_=Vint(body,ref at,false,out _);if(body.Length-at<4)throw Error();
                    var relative=BinaryPrimitives.ReadInt16BigEndian(body[at..]);var flags=body[at+2];at+=3;
                    if((flags&6)!=0)throw Error(); // Browser recordings use un-laced Opus packets.
                    var duration=OpusSeconds(body[at..]);var end=(cluster+relative)*s.Scale+duration;
                    if(end<0)throw Error();s.End=Math.Max(s.End,end);s.Packet=true;break;
                case 0x1a45dfa3:case 0x18538067:case 0x1549a966:case 0x1654ae6b:case 0xae:case 0x1f43b675:case 0xa0:
                    WalkWebm(body,s,depth+1,id==0x1f43b675?0:cluster);break;
            }
        }
    }
    private static ulong Vint(ReadOnlySpan<byte> data,ref int p,bool id,out bool unknown)
    {
        if(p>=data.Length || data[p]==0)throw Error();var first=data[p++];var length=1;var mask=0x80;
        while((first&mask)==0){length++;mask>>=1;}
        if(length>(id?4:8) || p+length-1>data.Length)throw Error();
        ulong value=(ulong)(id?first:first&(mask-1));for(var i=1;i<length;i++)value=(value<<8)|data[p++];
        unknown=!id && value==((1UL<<(7*length))-1);return value;
    }
    private static double OpusSeconds(ReadOnlySpan<byte> packet)
    {
        if(packet.Length<2)throw Error();var config=packet[0]>>3;var code=packet[0]&3;
        var frames=code==0?1:code<3?2:packet[1]&63;
        var ms=config<12?new[]{10d,20,40,60}[config&3]:config<16?new[]{10d,20}[config&1]:new[]{2.5,5,10,20}[config&3];
        if(frames==0 || ms*frames>120)throw Error();return ms*frames/1000;
    }
    private static double Ogg(ReadOnlySpan<byte> data)
    {
        var p=0;uint? serial=null;uint sequence=0;ulong granule=0;var head=false;var eos=false;var payload=0;ushort skip=0;
        while(p<data.Length) {
            if(data.Length-p<27 || !data.Slice(p,4).SequenceEqual("OggS"u8) || data[p+4]!=0)throw Error();
            var count=data[p+26];if(data.Length-p<27+count)throw Error();var size=0;for(var i=0;i<count;i++)size+=data[p+27+i];
            if(data.Length-p<27+count+size)throw Error();
            var id=BinaryPrimitives.ReadUInt32LittleEndian(data[(p+14)..]);var seq=BinaryPrimitives.ReadUInt32LittleEndian(data[(p+18)..]);
            if(serial is null)serial=id;else if(serial!=id)throw Error();if(seq!=sequence++)throw Error();
            var body=data.Slice(p+27+count,size);
            if(!head) { if(body.Length<19 || !body[..8].SequenceEqual("OpusHead"u8) || body[9] is <1 or >2)throw Error();head=true;skip=BinaryPrimitives.ReadUInt16LittleEndian(body[10..]); }
            else if(body.Length>0 && !body.StartsWith("OpusTags"u8))payload+=body.Length;
            var position=BinaryPrimitives.ReadUInt64LittleEndian(data[(p+6)..]);if(position!=ulong.MaxValue)granule=Math.Max(granule,position);
            eos=(data[p+5]&4)!=0;p+=27+count+size;
        }
        if(!head || !eos || payload<2 || granule<=skip)throw Error();return (granule-skip)/48000d;
    }
    private sealed class Mp4State {internal bool Ftyp,Mdat,Audio;internal double Duration;internal uint Scale,DefaultDuration;internal ulong DecodeEnd,MaxDecodeEnd;}
    private static double Mp4(ReadOnlySpan<byte> data) {var s=new Mp4State();WalkMp4(data,s,0);if(!s.Ftyp || !s.Mdat || !s.Audio || s.Scale==0)throw Error();return Math.Max(s.Duration,Math.Max(s.DecodeEnd,s.MaxDecodeEnd)/(double)s.Scale);}
    private static void WalkMp4(ReadOnlySpan<byte> data,Mp4State s,int depth)
    {
        if(depth>12)throw Error();
        for(var p=0;p<data.Length;) {
            if(data.Length-p<8)throw Error();var size=(ulong)BinaryPrimitives.ReadUInt32BigEndian(data[p..]);var type=Encoding.ASCII.GetString(data.Slice(p+4,4));var h=8;
            if(size==1){if(data.Length-p<16)throw Error();size=BinaryPrimitives.ReadUInt64BigEndian(data[(p+8)..]);h=16;}
            if(size==0)size=(ulong)(data.Length-p);if(size<(ulong)h || size>(ulong)(data.Length-p))throw Error();var body=data.Slice(p+h,checked((int)size)-h);p+=checked((int)size);
            switch(type) {
                case "ftyp":s.Ftyp=body.Length>=8;break;
                case "mdat":s.Mdat|=body.Length>0;break;
                case "hdlr":if(body.Length<12)throw Error();if(!body.Slice(8,4).SequenceEqual("soun"u8))throw Error();s.Audio=true;break;
                case "mdhd":
                    if(body.Length<24)throw Error();var v=body[0];var at=v==1?20:12;if(body.Length<at+(v==1?12:8))throw Error();s.Scale=BinaryPrimitives.ReadUInt32BigEndian(body[at..]);
                    var duration=v==1?BinaryPrimitives.ReadUInt64BigEndian(body[(at+4)..]):BinaryPrimitives.ReadUInt32BigEndian(body[(at+4)..]);if(s.Scale==0)throw Error();s.Duration=duration/(double)s.Scale;break;
                case "tfhd":
                    if(body.Length<8)throw Error();var flags=BinaryPrimitives.ReadUInt32BigEndian(body)&0xffffff;var off=8;if((flags&1)!=0)off+=8;if((flags&2)!=0)off+=4;
                    if((flags&8)!=0){s.DefaultDuration=BinaryPrimitives.ReadUInt32BigEndian(body[off..]);}break;
                case "tfdt":if(body.Length<8)throw Error();s.DecodeEnd=body[0]==1?BinaryPrimitives.ReadUInt64BigEndian(body[4..]):BinaryPrimitives.ReadUInt32BigEndian(body[4..]);break;
                case "trun":
                    if(body.Length<8)throw Error();var f=BinaryPrimitives.ReadUInt32BigEndian(body)&0xffffff;var samples=BinaryPrimitives.ReadUInt32BigEndian(body[4..]);if(samples>100000)throw Error();var offset=8;if((f&1)!=0)offset+=4;if((f&4)!=0)offset+=4;
                    var stride=4*new[]{0x100,0x200,0x400,0x800}.Count(bit=>(f&bit)!=0);
                    if(offset>body.Length || (stride>0 && samples>(body.Length-offset)/stride))throw Error();
                    if(stride==0){if(s.DefaultDuration==0)throw Error();s.DecodeEnd=checked(s.DecodeEnd+(ulong)s.DefaultDuration*samples);s.MaxDecodeEnd=Math.Max(s.MaxDecodeEnd,s.DecodeEnd);break;}
                    for(var i=0;i<samples;i++){uint d=s.DefaultDuration;if((f&0x100)!=0){d=BinaryPrimitives.ReadUInt32BigEndian(body[offset..]);offset+=4;}if(d==0)throw Error();s.DecodeEnd=checked(s.DecodeEnd+d);s.MaxDecodeEnd=Math.Max(s.MaxDecodeEnd,s.DecodeEnd);if((f&0x200)!=0)offset+=4;if((f&0x400)!=0)offset+=4;if((f&0x800)!=0)offset+=4;if(offset>body.Length)throw Error();}break;
                case "moov":case "trak":case "mdia":case "minf":case "stbl":case "moof":case "traf":WalkMp4(body,s,depth+1);break;
            }
        }
    }
    private static ulong UInt(ReadOnlySpan<byte> data) {if(data.Length is <1 or >8)throw Error();ulong value=0;foreach(var b in data)value=(value<<8)|b;return value;}
    private static SimulationError Error(string code="invalid_audio")=>new(422,code,"The recording is empty, invalid or outside the supported limits.");
}
