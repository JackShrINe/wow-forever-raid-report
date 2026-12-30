using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal partial class Report : Form {
    [STAThread]
    public static void Main(){
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Report());
    }
    internal ReferenceTable refs=ReferenceTable.Load();
    internal List<Pull> runs=new List<Pull>();
    internal List<Pull> visible=new List<Pull>();
    internal Pull focus;
    internal string user="",mode="未载入",status="打开 WoWCombatLog 文本，或将文件拖到这个窗口。";
    internal string[] paths;
    internal int first,hot=-1;
    internal bool onlyWins,example,follow=true,working,refreshing;
    Live live;
    readonly System.Windows.Forms.Timer tick=new System.Windows.Forms.Timer();
    CancellationTokenSource cancel;
    internal const int PageSize=8;
    internal Report() {
        Text="团本战报  ·  个人输出复盘";StartPosition=FormStartPosition.CenterScreen;
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        FormBorderStyle=FormBorderStyle.None;DoubleBuffered=true;MaximizeBox=false;
        AutoScaleMode=AutoScaleMode.None;ClientSize=new Size(W,H);
        KeyPreview=true;AllowDrop=true; SetupArt();
        DragEnter+=delegate(object sender,DragEventArgs e){
            if(!working&&live==null&&e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=DragDropEffects.Copy;
        };
        DragDrop+=delegate(object sender,DragEventArgs e){
            if(!working&&live==null)OpenFiles((string[])e.Data.GetData(DataFormats.FileDrop));
        };
        tick.Interval=400;tick.Tick+=delegate{Poll();};
        FormClosing+=delegate{if(cancel!=null)cancel.Cancel();tick.Stop();};
        FormClosed+=delegate{tick.Dispose();DisposeArt();};
        RefreshControls();
    }
    static string TimeOf(double seconds){
        int s=(int)Math.Round(Math.Max(0,seconds));return (s/60).ToString("00")+":"+(s%60).ToString("00");
    }
    internal static string DisplayScore(double? score){
        return !score.HasValue?"—":score>99.9?">99.9":score<0.1?"<0.1":score.Value.ToString("0.0");
    }
    internal void SelectPull(Pull p,bool scroll=true){
        focus=p;
        int index=p==null?-1:visible.IndexOf(p);
        if(scroll&&index>=0){if(index<first)first=index;else if(index>=first+PageSize)first=index-PageSize+1;}
        first=Math.Max(0,Math.Min(first,visible.Count-PageSize));
        RefreshControls();Invalidate();
    }
    internal void ListPulls(bool latest){
        visible=runs.Where(p=>!onlyWins||p.Kill).ToList();
        SelectPull(latest||focus==null||!visible.Contains(focus)?visible.LastOrDefault():focus,latest);
    }
    void PickFile(){
        if(working){if(cancel!=null)cancel.Cancel();return;}
        using(var d=new OpenFileDialog{Title="选择战斗日志，可多选",Multiselect=true,Filter="战斗日志 (*.txt;*.log)|*.txt;*.log"}){
            if(d.ShowDialog(this)==DialogResult.OK)OpenFiles(d.FileNames);
        }
    }
    internal async void OpenFiles(string[] files) {
        if(working||live!=null||files==null||files.Length==0)return;
        if(files.Any(s=>!(s.EndsWith(".txt",StringComparison.OrdinalIgnoreCase)||s.EndsWith(".log",StringComparison.OrdinalIgnoreCase))||!File.Exists(s))){
            status="请选择 .txt 或 .log 战斗日志文件。";Invalidate();return;
        }
        var token=new CancellationTokenSource();cancel=token;working=true;
        status="正在读取本地文件…";RefreshControls();Invalidate();
        string name=user;
        try{
            var progress=new Progress<int>(x=>{if(working&&cancel==token){status="正在解析战斗日志  "+x+"%";Invalidate();}});
            var data=await Task.Run(()=>LogFiles.Analyze(files,name,x=>((IProgress<int>)progress).Report(x),token.Token),token.Token);
            token.Token.ThrowIfCancellationRequested();
            if(IsDisposed)return;
            runs=data;paths=files;example=false;onlyWins=false;first=0;
            mode="战后复盘";
            string source=files.Length>1?files.Length+" 份日志":Path.GetFileName(files[0]);
            int missing=runs.Count(p=>p.Player==""||p.Ambiguous);
            status=runs.Count==0?"没有首领开战事件。请确认导出的是完整的战斗日志。":
                missing>0?missing+" 场未识别本人，请点「角色」输入姓名并重新分析。":
                source+"   ·   "+runs.Count+" 次尝试   ·   "+runs.Count(p=>p.Kill)+" 次击杀";
            ListPulls(true);
        }catch(OperationCanceledException){status="已取消读取，原结果保留。";}
        catch(Exception e){status="读取失败，请检查文件和权限。";if(!IsDisposed)MessageBox.Show(this,e.Message,"无法读取日志");}
        finally{cancel=null;token.Dispose();working=false;if(!IsDisposed){RefreshControls();Invalidate();}}
    }
    internal async void UpdateTable(){
        if(refreshing)return;
        refreshing=true;updateState="更新中…";RefreshControls();
        try{
            var prog=new Progress<string>(s=>{if(refreshing&&!IsDisposed){updateState=s;RefreshControls();}});
            string msg=await Task.Run(()=>Updater.Refresh(ReferenceTable.PathName,(n,all,title)=>
                ((IProgress<string>)prog).Report(n+" / "+all)));
            if(IsDisposed)return;
            refs=ReferenceTable.Load();status=msg+"，当前战报已重新计算。";
        }catch(Exception ex){
            status="更新失败，继续使用上次基准。";
            if(!IsDisposed)MessageBox.Show(this,ex.Message+"\n原有基准仍可离线使用。","基准更新");
        }finally{refreshing=false;if(!IsDisposed){RefreshControls();Invalidate();}}
    }
    void OnLive(){
        if(live!=null){EndLive();return;}
        using(var d=new FolderBrowserDialog{Description="请选择 Logs 文件夹。只读新增记录。国服限制游戏内显示第三方评分，建议战后打开完整日志复盘。",ShowNewFolderButton=false}){
            if(paths!=null&&paths.Length>0)d.SelectedPath=Path.GetDirectoryName(paths[0]);
            if(d.ShowDialog(this)!=DialogResult.OK)return;
            try{StartLive(d.SelectedPath);}
            catch(Exception e){MessageBox.Show(this,e.Message,"无法读取目录");}
        }
    }
    internal void StartLive(string folder){
        live=new Live(folder,user);runs=live.Session.Runs;
        mode="跟读日志";paths=null;example=false;onlyWins=false;follow=true;first=0;
        status="等待新行。请在开怪前确认 /combatlog 已开启。";ListPulls(true);tick.Start();
    }
    internal void EndLive(){
        tick.Stop();if(live==null)return;
        string src=live.FileName;
        live.Session.Boundary();live=null;
        paths=src==""?null:new[]{src};mode="已停止";status="已停止跟读。点击「打开日志」可重新分析完整文件。";
        ListPulls(false);
    }
    void Poll(){
        if(live==null)return;
        try{
            int before=runs.Count;bool done=before>0&&runs[before-1].Ended;
            live.Poll();status=live.Info+"    ·    "+Path.GetFileName(live.FileName);
            if(before!=runs.Count||(!done&&runs.Count>0&&runs.Last().Ended))ListPulls(follow);
            else {RefreshControls();Invalidate();}
        }catch(UnauthorizedAccessException){EndLive();status="无法读取，请检查目录权限。";}
         catch(DirectoryNotFoundException){EndLive();status="日志目录已断开。";}
         catch(IOException){status="等待文件恢复可读…";Invalidate();}
    }
    void ChooseName(){
        using(var modal=new Form{StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,
            MaximizeBox=false,ShowInTaskbar=false,Text="识别本人",BackColor=Dark,ClientSize=new Size(408,176)}){
            var explain=new Label{Left=20,Top=15,Width=370,Height=55,ForeColor=Ink,Font=BodyFont,
                Text="留空使用日志里的本人标记。识别失败时请填写自己的角色名。遇到同名角色，请按「角色名-服务器名」填写。"};
            var t=new TextBox{Left=22,Top=74,Width=364,Font=BodyFont,Text=user,MaxLength=80};
            var ok=new Button{Text=paths!=null?"重新分析":"确定",DialogResult=DialogResult.OK,Bounds=new Rectangle(268,117,118,36),Font=BodyFont};
            var clear=new Button{Text="恢复自动",Bounds=new Rectangle(20,117,118,36),Font=BodyFont};clear.Click+=delegate{t.Clear();};
            modal.Controls.AddRange(new Control[]{explain,t,ok,clear});modal.AcceptButton=ok;
            if(modal.ShowDialog(this)==DialogResult.OK){
                user=t.Text.Trim();RefreshControls();Invalidate();
                if(paths!=null)OpenFiles(paths);
            }
        }
    }
    internal void SetSpec(int key) {
        if(focus==null||focus.Blocked||!(key==0||Specs.IsOutput(key)))return;
        if(key!=0&&focus.ClassId!=0&&focus.ClassId!=key/10)return;
        focus.Override=key;RefreshControls();Invalidate();
    }
    internal int ApplyMissing(bool apply){
        if(focus==null||focus.Player.Length==0||focus.Override==0||focus.Ambiguous||focus.Blocked)return 0;
        int n=0;
        foreach(var p in runs) {
            if(p==focus||p.Player!=focus.Player||p.Ambiguous||p.Spec!=0||p.Active)continue;
            if(p.ClassId!=0&&p.ClassId!=focus.Override/10)continue;
            if(apply)p.Override=focus.Override;
            n++;
        }
        if(apply){status="已为同一角色的 "+n+" 场待确认战斗指定"+Specs.Name(focus.Spec)+"。";Invalidate();}
        return n;
    }
    void ChooseSpec(){
        if(focus==null||focus.Blocked)return;
        var m=new ContextMenuStrip{Font=BodyFont,ShowImageMargin=false};
        m.Items.Add("自动识别    "+Specs.Name(focus.AutoSpec),null,delegate{SetSpec(0);});
        int pending=ApplyMissing(false);
        if(pending>0)m.Items.Add("将"+Specs.Name(focus.Override)+"用于该角色其他 "+pending+" 场待确认战斗",null,delegate{ApplyMissing(true);});
        m.Items.Add(new ToolStripSeparator());
        foreach(var g in Specs.Keys.Keys.Where(k=>focus.ClassId==0||focus.ClassId==k/10).GroupBy(k=>k/10)) {
            var sub=new ToolStripMenuItem(ClassName(g.Key));
            foreach(int item in g) {
                int key=item;
                var option=new ToolStripMenuItem(Specs.Name(key)){Checked=key==focus.Override};
                option.Click+=delegate{SetSpec(key);};
                if(focus.ClassId==0)sub.DropDownItems.Add(option);else m.Items.Add(option);
            }
            if(focus.ClassId==0)m.Items.Add(sub);
        }
        m.Closed+=delegate{if(IsHandleCreated&&!IsDisposed)BeginInvoke((MethodInvoker)delegate{m.Dispose();});};m.Show(edit,new Point(0,edit.Height));
    }
    string ClassName(int n){return new Dictionary<int,string>{{1482,"法师"},{1484,"德鲁伊"},{1485,"猎人"},{1486,"圣骑士"},
        {1487,"牧师"},{1488,"潜行者"},{1489,"萨满"},{1490,"术士"},{1491,"战士"}}[n];}
    internal void Demo(){
        if(live!=null||working)return;
        var ids=new[]{3337,3344,3339,3340,3338,3345,3346,3341,3342,3343,3347,3348,3349};
        var sec=new[]{150,110,209,197,194,177,245,132,293,184,236,232,361};
        var amt=new[]{158500,75500,124500,129500,108500,121500,157000,95500,190000,122800,182500,217500,229000};
        runs=new List<Pull>();DateTime stamp=new DateTime(2026,12,24,19,30,0);
        for(int i=0;i<ids.Length;i++){
            Band b=refs.Get(ids[i],14821);
            runs.Add(new Pull{Start=stamp,Last=stamp.AddMilliseconds(sec[i]*1000),AutoSpec=14821,ClassId=1482,Hits=1,
              Id=ids[i],Name=b==null?ids[i].ToString():b.Boss,Personal=amt[i],Player="示例法师",
              Reason="演示数据",Active=false,Ended=true,Kill=true});
            stamp=stamp.AddSeconds(sec[i]+240);
        }
        paths=null;example=true;mode="示例战报";onlyWins=false;first=4;focus=runs[9];status="仅供演示   ·   海山 13 场模拟战斗，按当前基准估算。";
        ListPulls(false);
    }
}
