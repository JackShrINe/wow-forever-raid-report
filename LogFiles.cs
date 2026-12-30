using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Collections.Generic;
using System.Linq;

internal static class LogFiles {
    internal static bool IsTextLog(string path) {
        string ext=Path.GetExtension(path);
        return String.Equals(ext,".txt",StringComparison.OrdinalIgnoreCase) ||
               String.Equals(ext,".log",StringComparison.OrdinalIgnoreCase);
    }
    public static List<Pull> Analyze(string[] names,string player,Action<int> report,CancellationToken cancel) {
        var parsed=new List<Pull>();
        var files=names.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(files.Any(name=>!IsTextLog(name)))throw new InvalidDataException("请选择 .txt 或 .log 战斗日志文件。");
        long total=0,done=0;int lastPct=-1;
        foreach(string name in files)total+=new FileInfo(name).Length;
        foreach(string name in files) {
            var c=new Combat(player);
            using(var file=new FileStream(name,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,262144,FileOptions.SequentialScan)) {
                long end=file.Length;
                // Bounded snapshot even if a client is still appending data.
                var partial=new Lines();var buf=new byte[262144];
                while(file.Position<end) {
                    cancel.ThrowIfCancellationRequested();
                    int read=file.Read(buf,0,(int)Math.Min(end-file.Position,buf.Length));if(read==0)break;
                    partial.Feed(buf,read,c);
                    done+=read;int pct=(int)Math.Min(100,100.0*done/Math.Max(total,1));
                    if(lastPct!=pct&&report!=null){report(pct);lastPct=pct;}
                }
                partial.Finish(c);c.Boundary();
            }
            parsed.AddRange(c.Runs);
        }
        return parsed.OrderBy(x=>x.Start).ToList();
    }
}

// Split bytes on LF before decoding; a multi-byte character can straddle two writes.
internal sealed class Lines {
    readonly MemoryStream tail=new MemoryStream();
    bool discard;
    public void Feed(byte[] data,int length,Combat c) {
        int start=0;
        while(start<length) {
            int lf=Array.IndexOf(data,(byte)10,start,length-start);
            int n=(lf<0?length:lf)-start;
            if(tail.Length+n>262144)discard=true;
            if(!discard && tail.Length==0 && lf>=0)ReadLine(data,start,n,c);
            else if(!discard)tail.Write(data,start,n);
            if(lf<0)break;
            Finish(c);start=lf+1;
        }
    }
    static void ReadLine(byte[] data,int start,int n,Combat c){
        while(n>0&&data[start+n-1]==13)n--;
        if(n>0)c.Read(Encoding.UTF8.GetString(data,start,n));
    }
    public void Finish(Combat c){
        if(!discard&&tail.Length>0)ReadLine(tail.GetBuffer(),0,(int)tail.Length,c);
        tail.SetLength(0);discard=false;
    }
}

internal sealed class Live {
    public readonly Combat Session;
    public string FileName="";
    public DateTime LastRead=DateTime.MinValue;
    readonly string folder;
    long offset;DateTime birth,scan;
    readonly byte[] bytes=new byte[65536];
    readonly byte[] checkpoint=new byte[4096];
    Lines pending=new Lines();
    public Live(string path,string player){
        folder=path;Session=new Combat(player);Locate(true);
    }
    void Locate(bool initial) {
        FileInfo latest=null;
        foreach(FileInfo fi in new DirectoryInfo(folder).EnumerateFiles("WoWCombatLog*")) {
            if(!fi.Exists||!LogFiles.IsTextLog(fi.Name))continue;
            if(latest==null||fi.LastWriteTimeUtc>latest.LastWriteTimeUtc||
             (fi.LastWriteTimeUtc==latest.LastWriteTimeUtc && fi.CreationTimeUtc>latest.CreationTimeUtc))latest=fi;
        }
        if(latest==null){
            if(FileName!="")Session.Boundary();
            FileName="";LastRead=DateTime.MinValue;return;
        }
        if(latest.FullName!=FileName||birth!=latest.CreationTimeUtc||latest.Length<offset){
            Session.Boundary();pending=new Lines();
            FileName=latest.FullName;birth=latest.CreationTimeUtc;offset=initial?latest.Length:0;
            LastRead=DateTime.MinValue;
            if(offset>0)using(var s=Open())if(!CheckPrefix(s,true))offset=0;
        }
    }
    FileStream Open(){
        return new FileStream(FileName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
    }
    // In-place truncation followed by a fast rewrite may preserve creation time and size.
    // Compare the beginning and the bytes immediately before our cursor, at most 4 KiB per poll.
    bool CheckPrefix(FileStream s,bool remember){
        int size=(int)Math.Min(offset,checkpoint.Length);
        int head=offset>size?size/2:size;
        int n=0;
        while(n<size) {
            s.Position=n<head?n:offset-size+n;
            int read=s.Read(bytes,n,(n<head?head:size)-n);
            if(read==0)return false;
            n+=read;
        }
        if(remember)Buffer.BlockCopy(bytes,0,checkpoint,0,size);
        else for(int i=0;i<size;i++)if(bytes[i]!=checkpoint[i])return false;
        return true;
    }
    public void Poll(bool force=false) {
        if(force||DateTime.UtcNow>=scan){Locate(false);scan=DateTime.UtcNow.AddSeconds(1);}
        if(FileName.Length==0)return;
        long previous=Session.Lines;
        using(var s=Open()){
            if(s.Length<offset || !CheckPrefix(s,false)){
                Session.Boundary();pending=new Lines();offset=0;LastRead=DateTime.MinValue;
            }
            long start=offset;
            s.Position=offset;
            for(int i=0;i<4;i++){
                int n=s.Read(bytes,0,bytes.Length);if(n==0)break;
                offset+=n;pending.Feed(bytes,n,Session);
            }
            if(offset!=start && !CheckPrefix(s,true)){
                Session.Boundary();pending=new Lines();offset=0;LastRead=DateTime.MinValue;
            }
        }
        Session.Sync();
        if(Session.Lines!=previous)LastRead=DateTime.UtcNow;
    }
    public string Info {
        get {
            if(FileName.Length==0)return "等待新日志文件";
            if(LastRead==DateTime.MinValue)return "等待开怪前的新增日志";
            double gap=(DateTime.UtcNow-LastRead).TotalSeconds;
            if(Session.Current!=null && Session.Current.Active) {
                double diff=(DateTime.Now-Session.Clock).TotalSeconds;
                if(diff>=0&&diff<3600)return String.Format("日志时间落后约 {0:0.0} 秒",diff);
            }
            return String.Format("距上次读到新行 {0:0} 秒",gap);
        }
    }
}
