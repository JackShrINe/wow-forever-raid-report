using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;

internal partial class Report {
    internal const int W=1080,H=654;
    static Color Hex(int h){return Color.FromArgb(unchecked((int)0xff000000)|h);}
    static Color Dark=Hex(0x0c1b20),Ink=Hex(0xf1eddb),Ivory=Hex(0xffe3a3),Muted=Hex(0xacc3c2),
        Gold=Hex(0xca9d54),Teal=Hex(0x84e2ce),Edge=Hex(0x85693f),Orange=Hex(0xf2b176);
    Dictionary<string,Font> fonts=new Dictionary<string,Font>();
    Font F(int size,bool bold=false,string family="Microsoft YaHei UI"){
        string k=family+size+bold;Font f;
        if(!fonts.TryGetValue(k,out f))fonts[k]=f=new Font(family,size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
        return f;
    }
    Font BodyFont {get{return F(14);}}
    Bitmap backdrop;
    ActionButton open,watch,role,refresh,view,filter,edit,prev,next,mini,exit;
    bool dragging;Point origin,location;
    string updateState="";
    ToolTip tooltip=new ToolTip{InitialDelay=400,ShowAlways=true};
    static void TextAt(Graphics g,string text,Font font,Color c,int x,int y,int w,int h,int align=0) {
        using(var fmt=new StringFormat{Alignment=align==0?StringAlignment.Near:align==1?StringAlignment.Center:StringAlignment.Far,
            LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap})
        using(var brush=new SolidBrush(c))g.DrawString(text,font,brush,new RectangleF(x,y,w,h),fmt);
    }
    static void Box(Graphics g,Color c,int x,int y,int w,int h){
        using(var b=new SolidBrush(c))g.FillRectangle(b,x,y,w,h);
    }
    static void Rule(Graphics g,Color c,int x,int y,int x2,int y2,float size=1){
        using(var p=new Pen(c,size))g.DrawLine(p,x,y,x2,y2);
    }
    static void Grad(Graphics g,Rectangle r,Color a,Color b,bool vertical=true) {
        using(var br=new LinearGradientBrush(r,a,b,vertical?90f:0f))g.FillRectangle(br,r);
    }
    static void Jewel(Graphics g,int x,int y,int radius,Color inner) {
        var pts=new Point[]{new Point(x,y-radius),new Point(x+radius,y),new Point(x,y+radius),new Point(x-radius,y)};
        using(var br=new SolidBrush(inner))g.FillPolygon(br,pts);
        using(var p=new Pen(Ivory,1))g.DrawPolygon(p,pts);
    }
    static void Border(Graphics g,int x,int y,int w,int h,Color c,int r){
        var poly=new[]{new Point(x+r,y),new Point(x+w-r,y),new Point(x+w,y+r),new Point(x+w,y+h-r),
            new Point(x+w-r,y+h),new Point(x+r,y+h),new Point(x,y+h-r),new Point(x,y+r)};
        using(var pen=new Pen(c))g.DrawPolygon(pen,poly);
    }
    static void Frame(Graphics g,int x,int y,int w,int h){
        Grad(g,new Rectangle(x,y,w,h),Color.FromArgb(207,11,32,38),Color.FromArgb(218,7,17,25));
        Border(g,x,y,w,h,Edge,7);
        Border(g,x+3,y+3,w-6,h-6,Color.FromArgb(48,231,183,101),5);
        foreach(int px in new[]{x+7,x+w-7})foreach(int py in new[]{y+7,y+h-7})Jewel(g,px,py,2,Edge);
    }
    sealed class ActionButton : Button {
        public int Kind;bool over;
        public ActionButton(){
            SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint,true);
            Cursor=Cursors.Hand;UseVisualStyleBackColor=false;FlatStyle=FlatStyle.Flat;
        }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);over=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);over=false;Invalidate();}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Color a=Kind==1?Hex(0x447f74):Kind==2?Hex(0x1a3b3f):Hex(0x263638);
            Color b=Kind==1?Hex(0x16443f):Kind==2?Hex(0x0f262b):Hex(0x101f25);
            bool highlight=Enabled&&(over||Focused);
            Grad(g,ClientRectangle,highlight?ControlPaint.Light(a,.14f):a,b);
            Border(g,0,0,Width-1,Height-1,highlight||Kind==1?Gold:Kind==2?Hex(0x547974):Hex(0x786244),4);
            Rule(g,Color.FromArgb(60,255,233,178),5,2,Width-6,2);
            TextAt(g,Text,Font,!Enabled?Hex(0x7a8c91):highlight?Ivory:Kind==1?Ink:Kind==2?Teal:Ivory,0,-1,Width,Height,1);
        }
    }
    ActionButton Btn(string title,int x,int y,int w,int h,int kind,Action click,string hint){
        var b=new ActionButton{Bounds=new Rectangle(x,y,w,h),Text=title,Kind=kind,Font=F(h>34?15:13,true)};
        b.Click+=delegate{click();}; Controls.Add(b);tooltip.SetToolTip(b,hint);return b;
    }
    void SetupArt(){
        backdrop=new Bitmap(W,H);
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("summit"))
        using(var image=Image.FromStream(stream))
        using(var g=Graphics.FromImage(backdrop)){
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.DrawImage(image,new Rectangle(0,0,W,H),0,0,image.Width,image.Width*H/W,GraphicsUnit.Pixel);
            Grad(g,new Rectangle(0,0,390,188),Color.FromArgb(207,4,15,21),Color.Transparent,false);
            using(var icon=Assembly.GetExecutingAssembly().GetManifestResourceStream("sigil"))
            using(var shield=new Icon(icon,new Size(64,64)))g.DrawIcon(shield,new Rectangle(23,48,60,60));
            Grad(g,new Rectangle(0,116,W,111),Color.Transparent,Color.FromArgb(186,5,15,20));
            Box(g,Color.FromArgb(45,3,13,20),0,227,W,H-227);
            Grad(g,new Rectangle(0,540,W,H-540),Color.Transparent,Color.FromArgb(235,6,18,22));
            Frame(g,22,231,592,370);Frame(g,628,231,430,370);
            Rule(g,Edge,22,611,1058,611);
            using(var pen=new Pen(Gold,1))g.DrawRectangle(pen,0,0,W-1,H-1);
        }
        open=Btn("打开日志",24,175,129,40,1,PickFile,"打开已打完的 WoWCombatLog 文件，可多选或直接拖入窗口");
        watch=Btn("跟读日志",163,175,114,40,0,OnLive,"选择 Logs 文件夹，从文件末尾开始跟读。请在开怪前开启");
        role=Btn("角色 · 自动",287,175,202,40,0,ChooseName,"自动识别失败时，手动输入自己的角色名");
        view=Btn("查看示例",499,175,105,40,0,Demo,"用海山 13 个首领的示例数据预览界面");
        refresh=Btn("更新基准",932,175,125,40,1,UpdateTable,"只联网下载公开输出统计，已载入的战斗同步重新估分");
        filter=Btn("仅看击杀",510,246,85,27,0,delegate{onlyWins=!onlyWins;first=0;follow=true;ListPulls(true);},"切换全部尝试和击杀");
        edit=Btn("选择专精",950,246,86,27,0,ChooseSpec,"仅修改当前场次。选择自动识别可取消手动设置");
        prev=Btn("〈",408,246,36,27,0,delegate{ScrollRows(-PageSize);},"上一页");
        next=Btn("〉",451,246,36,27,0,delegate{ScrollRows(PageSize);},"下一页");
        mini=Btn("—",1008,12,28,25,0,delegate{WindowState=FormWindowState.Minimized;},"最小化");
        exit=Btn("×",1040,12,28,25,0,Close,"关闭");
        BackColor=Dark;
    }
    void DisposeArt(){
        if(backdrop!=null)backdrop.Dispose();tooltip.Dispose();
        foreach(var font in fonts.Values)font.Dispose();
    }
    void RefreshControls(){
        if(open==null)return;
        open.Text=working?"取消读取":"打开日志";open.Enabled=live==null;
        watch.Text=live==null?"跟读日志":"停止跟读";watch.Enabled=!working;
        view.Enabled=role.Enabled=!working&&live==null;
        view.Text=example?"示例模式":"查看示例";
        refresh.Enabled=!refreshing;refresh.Text=refreshing?updateState:"更新基准";
        filter.Text=onlyWins?"全部尝试":"仅看击杀";filter.Enabled=!working&&runs.Count>0;
        edit.Enabled=focus!=null&&!focus.Blocked&&!working;
        edit.Text=focus!=null&&focus.Override!=0?"改选专精":"选择专精";
        prev.Enabled=first>0;next.Enabled=first+PageSize<visible.Count;
        string who=user;
        if(who=="")who=focus!=null && !example && focus.Player!="" ? focus.Player.Split('-')[0]+"（自动）":"自动";
        role.Text="角色 · "+(who.Length>10?who.Substring(0,9)+"…":who);
    }
    void ScrollRows(int delta){
        first=Math.Min(Math.Max(0,first+delta),Math.Max(0,visible.Count-PageSize));follow=false;
        RefreshControls();Invalidate();
    }
    int Hit(Point p){
        if(p.X<29||p.X>=605||p.Y<310||p.Y>=310+PageSize*35)return -1;
        int row=(p.Y-310)/35+first;return row>=visible.Count?-1:row;
    }
    protected override void OnMouseWheel(MouseEventArgs e){
        if(e.Delta!=0)ScrollRows(e.Delta>0?-3:3);
    }
    protected override void OnMouseDown(MouseEventArgs e){
        if(e.Button!=MouseButtons.Left)return;
        if(e.Y<163){dragging=true;origin=MousePosition;location=Location;Capture=true;return;}
        int row=Hit(e.Location);
        if(row>=0){follow=row==visible.Count-1;SelectPull(visible[row]);}
    }
    protected override void OnMouseMove(MouseEventArgs e){
        if(dragging){var p=MousePosition;Location=new Point(location.X+p.X-origin.X,location.Y+p.Y-origin.Y);return;}
        int row=Hit(e.Location);
        if(hot!=row){hot=row;Cursor=row>=0?Cursors.Hand:Cursors.Default;Invalidate();}
    }
    protected override void OnMouseUp(MouseEventArgs e){dragging=false;Capture=false;}
    protected override void OnKeyDown(KeyEventArgs e){
        if(e.Control&&e.KeyCode==Keys.O&&open.Enabled)PickFile();
        if(e.KeyCode==Keys.PageUp)ScrollRows(-PageSize);
        if(e.KeyCode==Keys.PageDown)ScrollRows(PageSize);
        if(e.KeyCode==Keys.Escape&&working&&cancel!=null)cancel.Cancel();
    }
    static Color Accent(double? value){return value>=95?Ivory:value>=75?Teal:Ink;}
    protected override void OnPaint(PaintEventArgs e) {
        Graphics g=e.Graphics;
        g.DrawImageUnscaled(backdrop,0,0);
        g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        Rule(g,Gold,30,35,63,35);Jewel(g,69,35,4,Teal);
        TextAt(g,"魔兽世界   /   无限",F(13,true),Ivory,83,22,245,26);
        for(int i=0;i<4;i++) {
            string glyph="团本战报".Substring(i,1);
            TextAt(g,glyph,F(39,true,"SimSun"),Dark,88+i*46,52,53,58);
            TextAt(g,glyph,F(39,true,"SimSun"),Ivory,87+i*46,50,53,58);
        }
        TextAt(g,"个人输出复盘    ·    "+mode,F(15,true),Ink,29,111,260,27);
        Grad(g,new Rectangle(640,175,285,41),Color.FromArgb(0,4,16,20),Color.FromArgb(200,4,16,20),false);
        TextAt(g,refs.Count+" 组基准   ·   "+refs.Date+(refs.Embedded?"  内置":""),F(14,true),Ink,635,176,281,37,2);
        PaintList(g);PaintCard(g);
        Jewel(g,32,631,4,live==null?Gold:Teal);
        TextAt(g,status,F(13),Ink,46,617,751,28);
        TextAt(g,"本地计算   ·   非 WCL 官方分数",F(13),Muted,806,617,249,28,2);
    }
    void PaintList(Graphics g){
        var scores=runs.Where(p=>p.Kill&&p.Score(refs).HasValue).Select(p=>p.Score(refs).Value).ToList();
        TextAt(g,"首领战斗",F(18,true),Ivory,43,242,100,33);
        string meta=visible.Count==0?"暂无分段":String.Format("{0}–{1} / {2} 场",first+1,Math.Min(first+PageSize,visible.Count),visible.Count);
        if(scores.Count>0)meta+="    击杀均分 "+scores.Average().ToString("0.0");
        TextAt(g,meta,F(13),Muted,145,244,254,31);
        Rule(g,Edge,40,281,595,281);
        int[] xx={43,230,293,365,456,538};int[] ww={178,60,69,88,69,56};
        string[] hh={"首领","结果","用时","专精","DPS","估分"};
        for(int i=0;i<hh.Length;i++)TextAt(g,hh[i],F(13),Muted,xx[i],282,ww[i],26,i<4?0:2);
        if(visible.Count==0){
            Jewel(g,318,368,14,Hex(0x287064));Jewel(g,318,368,5,Ivory);
            Rule(g,Edge,192,368,294,368);Rule(g,Edge,342,368,444,368);
            string line=working?"正在解析本地日志":onlyWins?"没有击杀场次":live!=null?"等待下一场首领战斗":"拖入战斗日志，查看每场输出";
            TextAt(g,line,F(20,true),Ink,44,395,547,40,1);
            TextAt(g,live!=null?"仅跟读启动后新增的记录":onlyWins?"点击「全部尝试」查看其他场次":"支持多选 WoWCombatLog*.txt   ·   自动识别角色和专精",F(14),Muted,40,443,555,29,1);
        }
        for(int i=first;i<Math.Min(first+PageSize,visible.Count);i++){
            Pull p=visible[i];int y=310+35*(i-first);bool active=p==focus;
            if(active||i==hot){
                Grad(g,new Rectangle(32,y,569,34),Color.FromArgb(active?185:75,41,107,97),Color.FromArgb(active?171:54,21,63,64),false);
                if(active)Box(g,Ivory,32,y+3,3,28);
            } else if(i%2==0)Box(g,Color.FromArgb(26,118,154,154),32,y,569,34);
            double? val=p.Score(refs);
            string[] cells={p.Name,p.Status,TimeOf(p.Seconds),p.SpecText,p.Hits>0&&!p.Ambiguous?p.Dps.ToString("0.0"):"—",DisplayScore(val)};
            for(int j=0;j<cells.Length;j++){
                Color c=j==1?(p.Active?Ivory:p.Kill?Teal:Orange):j==5?Accent(val):j==0&&active?Ivory:j==2||j==3?Muted:Ink;
                TextAt(g,cells[j],F(j==5?16:j==1||j==3?13:14,j==5||j==0&&active),c,xx[j],y-1,ww[j],35,j<4?0:2);
            }
        }
        if(visible.Count>PageSize){
            int h=280*PageSize/visible.Count;h=Math.Max(12,h);int y=310+(280-h)*first/(visible.Count-PageSize);Box(g,Gold,604,y,3,h);
        }
    }
    void PaintCard(Graphics g){
        Pull p=focus;
        TextAt(g,p==null?"单场详情":p.Name,F(18,true),Ivory,648,242,292,33);
        Rule(g,Edge,647,281,1038,281);
        if(p==null){
            string[] steps={"选取战斗日志","确认输出专精","对照同专精击杀数据"};
            string[] notes={"打开已有文件，或开怪前选择跟读。","按天赋识别，缺失时可分场手选。","只统计本人及可归属的宠物伤害。"};
            for(int i=0;i<3;i++){
                int y=304+i*84;Jewel(g,675,y+18,17,Hex(0x17433f));
                TextAt(g,(i+1).ToString(),F(14,true),Ivory,659,y+3,32,29,1);
                TextAt(g,steps[i],F(16,true),Ink,708,y,330,31);
                TextAt(g,notes[i],F(14),Muted,708,y+30,330,27);
            }
            TextAt(g,"23 个首领     /     20 个输出专精",F(14,true),Teal,648,553,388,27,1);
            return;
        }
        string how=p.Override!=0?"本场手选":p.Reason;
        TextAt(g,(p.Player.Length==0?"本人未识别":p.Player)+"   ·   "+p.SpecText+"   ·   "+how,F(13),Muted,648,288,390,26);
        double? score=p.Score(refs);
        var rect=new Rectangle(657,327,128,128);
        using(var ring=new Pen(Hex(0x355454),6))g.DrawArc(ring,rect,135,270);
        if(score.HasValue)using(var ring=new Pen(Teal,6))g.DrawArc(ring,rect,135,Math.Max(.1f,270*(float)score/100));
        using(var outer=new Pen(Gold,1))g.DrawArc(outer,649,319,144,144,135,270);
        Jewel(g,721,320,5,Ivory);
        TextAt(g,DisplayScore(score),F(32,true,"Segoe UI"),Ivory,656,350,131,53,1);
        TextAt(g,p.Active?"当前估分":"相对估分",F(14),Muted,657,400,130,25,1);
        TextAt(g,"累计 DPS",F(14),Muted,816,325,219,24);
        TextAt(g,p.Hits>0&&!p.Ambiguous?p.Dps.ToString("N1"):"—",F(34,true,"Segoe UI"),Ink,815,345,220,51);
        TextAt(g,"总伤害   "+p.Amount.ToString("N0"),F(14),Ink,816,399,219,22);
        TextAt(g,"含宠物   "+p.Pets.ToString("N0"),F(14),Muted,816,424,219,22);
        Rule(g,Edge,647,464,1038,464);
        var b=refs.Get(p.Id,p.Spec);
        string[] title={"P50 中位","P75 参考","样本人数"};
        string[] value=b==null?new[]{"—","—","—"}:new[]{b.Low.ToString("N0"),b.High.ToString("N0"),b.Players.ToString("N0")};
        for(int i=0;i<3;i++){
            int x=651+132*i;
            TextAt(g,title[i],F(13),Muted,x,470,120,25,1);
            TextAt(g,value[i],F(20,true,"Segoe UI"),Ink,x,493,120,32,1);
            if(i<2)Rule(g,Hex(0x3d5451),x+125,481,x+125,518);
        }
        string notice=p.Note(refs);
        TextAt(g,notice,F(13),score.HasValue?Muted:Orange,648,528,390,23,1);
        string line=p.Start.ToString("MM/dd  HH:mm:ss")+"    ·    "+TimeOf(p.Seconds)+"    ·    "+p.Status;
        if(b!=null&&p.CanScore)line+="    ·    "+(p.Dps>=b.High?"高于 P75 ":"距 P75 ")+Math.Abs(p.Dps-b.High).ToString("0.0");
        TextAt(g,line,F(13,true),Teal,645,557,394,26,1);
    }
}
