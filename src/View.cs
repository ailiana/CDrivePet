using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace CDrivePet
{
    internal enum Mode { Idle, Scanning, Preparing, Cleaning, Done }
    internal sealed class PetView:FrameworkElement
    {
        internal readonly Artwork Art=new Artwork();
        internal Mode State=Mode.Idle;
        internal double Progress,Time,Phase;
        internal string Title="",Line="";
        internal bool Greeting,Positive=true;
        internal const double PanelWidth=356,PanelHeight=246,PetWidth=182,PetHeight=196;
        static readonly CultureInfo Chinese=CultureInfo.GetCultureInfo("zh-CN");
        static readonly FontFamily Font=new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");
        static SolidColorBrush B(string value){
            var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));b.Freeze();return b;
        }
        static readonly Brush Ink=B("#152848"),Paper=B("#FFF9EA"),Blue=B("#3862F4"),Teal=B("#32DBAB"),Muted=B("#425779"),
            Hint=B("#E4EBFF"),LineColor=B("#A2B5E4"),Ghost=B("#140E2550"),White=B("#FFFFFF"),Target=B("#01FFFFFF"),Gold=B("#FFCF45");
        static Pen P(Brush b,double w){
            var p=new Pen(b,w){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
            p.Freeze();return p;
        }
        static void Text(DrawingContext dc,string value,double x,double y,double size,Brush brush,bool bold=false,int align=0,double max=330){
            var line=new FormattedText(value??"",Chinese,FlowDirection.LeftToRight,
                new Typeface(Font,FontStyles.Normal,bold?FontWeights.Bold:FontWeights.Normal,FontStretches.Normal),
                size,brush,1.0);
            if(line.Width>max){line.MaxTextWidth=max;line.MaxLineCount=1;line.Trimming=TextTrimming.CharacterEllipsis;}
            dc.DrawText(line,new Point(x-(align==1?line.Width/2:align==2?line.Width:0),y-line.Height/2));
        }
        static void Bubble(DrawingContext d){
            d.DrawRoundedRectangle(Ghost,null,new Rect(14,7,154,34),17,17);
            d.DrawRoundedRectangle(Paper,P(Ink,2),new Rect(14,4,154,34),17,17);
            d.DrawGeometry(Paper,P(Ink,2),Geometry.Parse("M96 38 L103 45 L109 38"));
            d.DrawLine(P(Paper,2.6),new Point(98,37.8),new Point(107,37.8));
            d.DrawGeometry(Gold,P(Ink,1.6),Geometry.Parse("M35 11 Q36 19 43 21 Q36 22 35 30 Q33 23 27 21 Q33 19 35 11 Z"));
            Text(d,"单击清理 C 盘",99,21,14,Ink,true,1);
        }
        internal void Draw(DrawingContext d){
            bool full=State!=Mode.Idle;
            Art.Update(Time,Phase,full);
            if(!full){
                d.DrawEllipse(Target,null,new Point(98,116),71,65);
                d.PushTransform(new MatrixTransform(.294,0,0,.294,-183,10));
                d.DrawDrawing(Art.Pet);d.Pop();
                if(Greeting||IsMouseOver)Bubble(d);
                return;
            }
            d.DrawRoundedRectangle(Ghost,null,new Rect(5,8,346,236),25,25);
            d.DrawRoundedRectangle(LineColor,P(Ink,2.4),new Rect(4,6,346,235),23,23);
            d.DrawRoundedRectangle(Paper,P(Ink,2.4),new Rect(4,3,346,233),23,23);
            bool done=State==Mode.Done;
            var accent=done&&Positive?Teal:Blue;
            if(done&&Positive){
                d.DrawEllipse(Teal,P(Ink,1.8),new Point(32,28),10,10);
                d.DrawGeometry(null,P(Ink,2.4),Geometry.Parse("M27 28 L31 32 L37 24"));
            }else{
                d.DrawEllipse(Hint,P(Ink,2.2),new Point(30,26),7.2,7.2);
                d.DrawLine(P(Ink,2.5),new Point(35,31),new Point(40,36));
            }
            Text(d,Title,50,28,17.6,Ink,true,0,184);
            if(done){
                d.DrawRoundedRectangle(Hint,null,new Rect(250,15,48,26),12,12);
                Text(d,"详情",274,28,13,Ink,true,1);
            }else if(State==Mode.Preparing){
                Text(d,"准备中",295,28,13,Muted,true,2);
            }else{
                Text(d,(int)Math.Floor(Math.Max(0,Math.Min(1,Progress))*100)+"%",294,28,16,Blue,true,2);
            }
            d.DrawEllipse(White,P(Ink,1.6),new Point(320,28),12,12);
            var close=P(Ink,2);
            d.DrawLine(close,new Point(316,24),new Point(324,32));
            d.DrawLine(close,new Point(324,24),new Point(316,32));
            d.PushTransform(new MatrixTransform(.294,0,0,.294,-9,6));
            d.DrawDrawing(Art.All);d.Pop();
            Text(d,Line,177,200,13.2,Muted,true,1,310);
            var track=new Rect(22,216,310,8);
            d.DrawRoundedRectangle(Hint,null,track,4,4);
            double pct=done?1:Math.Max(0,Math.Min(1,Progress));
            if(State==Mode.Preparing){
                d.PushClip(new RectangleGeometry(track,4,4));
                double lead=22+((Time*180)%420)-90;
                d.DrawRoundedRectangle(Blue,null,new Rect(lead,216,90,8),4,4);d.Pop();
            }else if(pct>0){
                d.DrawRoundedRectangle(accent,null,new Rect(22,216,310*pct,8),4,4);
            }
            d.DrawRoundedRectangle(null,P(Ink,1.5),track,4,4);
        }
        protected override void OnRender(DrawingContext d){Draw(d);}
    }
}
