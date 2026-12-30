using System;
using System.IO;
using System.Windows.Forms;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Linq;
using System.Text;
class WindowChecks {
    static void Snapshot(Report r,string path){
        r.Refresh();Application.DoEvents();
        using(var img=new Bitmap(r.Width,r.Height)){
            r.DrawToBitmap(img,r.ClientRectangle);img.Save(path,System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    static void Expect(bool ok,string e){if(!ok)throw new InvalidOperationException(e);}
    static void Wait(Report r){
        int n=0;while(r.working||r.refreshing){Application.DoEvents();Thread.Sleep(10);if(++n>16000)throw new TimeoutException();}
    }
    [STAThread] public static void Main(string[] args){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        string dir=AppDomain.CurrentDomain.BaseDirectory;
        string file=Path.Combine(dir,"WoWCombatLog-Checks-"+Guid.NewGuid().ToString("N")+".txt");
        string start="12/30/2026 20:00:00.0008  ENCOUNTER_START,3343,\"追踪者静风\",242,20,2981\r\n";
        string damage="12/30/2026 20:00:06.0008  SPELL_DAMAGE,Player-001,\"试验-测试服\",0x511,0,Creature-1,\"首领\",0xa48,0,999,\"伤害\",4,6930,6930,-1,4,0,0,0,nil,nil,nil,ST\r\n";
        string stop="12/30/2026 20:00:10.0008  ENCOUNTER_END,3343,\"追踪者静风\",242,20,1,10000\r\n";
        try{
            using(var ui=new Report{Opacity=0,ShowInTaskbar=false}){
                ui.Show();
                Expect(ui.refs.Count>=455,"reference table not loaded");
                Snapshot(ui,Path.Combine(dir,"home.png"));ui.Demo();
                Expect(ui.focus.Id==3343&&ui.visible.Count==13,"selection");
                Snapshot(ui,Path.Combine(dir,"preview.png"));
                File.WriteAllText(file,start+damage+stop,new UTF8Encoding(false));
                ui.OpenFiles(new[]{file});Wait(ui);
                Expect(ui.focus.Spec==0&&ui.focus.Player=="试验-测试服"&&ui.focus.Hits==1,"find self");
                ui.SetSpec(14821);Expect(ui.focus.Spec==14821&&ui.focus.Score(ui.refs)>0,"manual");
                var missing=new Pull{Player=ui.focus.Player,Active=false};
                var other=new Pull{Player="Other",Active=false};var known=new Pull{Player=ui.focus.Player,AutoSpec=14822,Active=false};
                ui.runs.AddRange(new[]{missing,other,known});
                Expect(ui.ApplyMissing(true)==1&&missing.Spec==14821&&other.Spec==0&&known.Spec==14822,"apply to same character missing only");
                ui.SetSpec(0);Expect(!ui.focus.Score(ui.refs).HasValue,"reset");
                ui.StartLive(dir);File.AppendAllText(file,start+damage);
                Thread.Sleep(500);Application.DoEvents();
                Expect(ui.focus!=null&&ui.focus.Active&&ui.focus.Amount==6930,"watch");
                File.AppendAllText(file,stop);
                Thread.Sleep(500);Application.DoEvents();
                Expect(ui.focus.Kill&&Math.Abs(ui.focus.Dps-693)<.01,"kill");ui.EndLive();
                if(args.Contains("--live")){ui.UpdateTable();Wait(ui);Console.WriteLine(ui.status);Expect(ui.status.StartsWith("已更新"),"update failed");}
                ui.Close();
            }
        }finally{File.Delete(file);}
        Console.WriteLine("Window checks passed");
    }
}
