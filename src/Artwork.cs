using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Xml.Linq;

namespace CDrivePet
{
    // A small, offline player for the embedded illustration. Only the drawing
    // primitives and SMIL tracks used in this specific SVG are needed.
    internal sealed class Artwork
    {
        readonly Dictionary<string, XElement> defs = new Dictionary<string, XElement>();
        readonly Dictionary<string, Brush> colors = new Dictionary<string, Brush>();
        readonly List<Action<double,double>> scene = new List<Action<double,double>>();
        readonly List<Action<double,double>> idle = new List<Action<double,double>>();
        public readonly DrawingGroup All = new DrawingGroup(), Pet = new DrawingGroup();
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string A(XElement e,string k,string d="") {return (string)e.Attribute(k) ?? d;}
        static double N(string s) {return double.Parse(s,Inv);}
        static double D(XElement e,string k,double d=0) {return e.Attribute(k)==null?d:N(A(e,k));}
        static double[] ListOf(string s) {return Regex.Split(s.Trim(),@"[ ,]+").Select(N).ToArray();}
        static Color ToColor(string s) {return (Color)ColorConverter.ConvertFromString(s);}
        static Brush Solid(string s) {var b=new SolidColorBrush(ToColor(s)); b.Freeze();return b;}
        internal Artwork()
        {
            XDocument xml;
            using(var file=Assembly.GetExecutingAssembly().GetManifestResourceStream("Pet.svg"))
                xml=XDocument.Load(file);
            foreach(var x in xml.Descendants().Where(e=>e.Attribute("id")!=null)) defs[A(x,"id")]=x;
            foreach(var x in defs.Values.Where(y=>y.Name.LocalName=="linearGradient")){
                var b=new LinearGradientBrush{StartPoint=new Point(D(x,"x1"),D(x,"y1")),EndPoint=new Point(D(x,"x2",1),D(x,"y2"))};
                foreach(var stop in x.Elements()){
                    var c=ToColor(A(stop,"stop-color")); c.A=(byte)(255*D(stop,"stop-opacity",1));
                    b.GradientStops.Add(new GradientStop(c,D(stop,"offset")));
                }
                b.Freeze(); colors["url(#"+A(x,"id")+")"]=b;
            }
            var style=new Ink{Stroke="#152848",Fill="none",Thickness=5.6,Color="#152848",Cap="round"};
            bool show=false;
            foreach(var node in defs["robot"].Parent.Elements()){
                string id=A(node,"id");
                if(id=="ground")show=true;
                if(!show)continue;
                bool pet=id=="robot"||A(node,"transform").StartsWith("translate(1110 ")||A(node,"transform").StartsWith("translate(1162 ");
                DrawingGroup drawing=Build(node,style,pet?idle:scene);
                All.Children.Add(drawing);
                if(pet)Pet.Children.Add(drawing);
                if(id=="success")break;
            }
            Update(0,0,true);
        }
        public void Update(double time,double phase,bool active)
        {
            foreach(var step in idle)step(time,active?phase:time%9.45);
            if(active)foreach(var step in scene)step(time,phase);
        }
        struct Ink{public string Stroke,Fill,Color,Cap;public double Thickness;}
        Brush Paint(string color,double opacity=1){
            if(color=="none")return null;
            Brush brush;
            if(!colors.TryGetValue(color,out brush)){brush=Solid(color);colors[color]=brush;}
            if(opacity==1)return brush;
            var b=brush.Clone();b.Opacity=opacity;b.Freeze();return b;
        }
        static Matrix MatrixFor(string type,double[] v){
            Matrix m=Matrix.Identity;
            switch(type){
                case "scale":m.Scale(v[0],v.Length>1?v[1]:v[0]);break;
                case "translate":m.Translate(v[0],v.Length>1?v[1]:0);break;
                case "rotate":m.RotateAt(v[0],v.Length>1?v[1]:0,v.Length>2?v[2]:0);break;
            }
            return m;
        }
        static Matrix TransformFor(string s){
            Matrix m=Matrix.Identity;
            foreach(Match match in Regex.Matches(s,@"(\w+)\(([^)]+)\)"))
                m.Prepend(MatrixFor(match.Groups[1].Value,ListOf(match.Groups[2].Value)));
            return m;
        }
        DrawingGroup Build(XElement x,Ink s,List<Action<double,double>> tracks){
            var g=new DrawingGroup{Opacity=D(x,"opacity",1)};
            s.Color=A(x,"color",s.Color);s.Fill=A(x,"fill",s.Fill);s.Stroke=A(x,"stroke",s.Stroke);
            if(s.Fill=="currentColor")s.Fill=s.Color;
            s.Thickness=D(x,"stroke-width",s.Thickness);s.Cap=A(x,"stroke-linecap",s.Cap);
            if(x.Attribute("transform")!=null)g.Transform=new MatrixTransform(TransformFor(A(x,"transform")));
            if(A(x,"clip-path")=="url(#surface)")g.ClipGeometry=Geometry.Parse(A(defs["lid"],"d"));
            Geometry shape=null;
            double cx=D(x,"cx"),cy=D(x,"cy"),rx=D(x,"rx",D(x,"r")),ry=D(x,"ry",rx);
            switch(x.Name.LocalName){
                case "use":
                    string key=x.Attributes().First(t=>t.Name.LocalName=="href").Value.Substring(1);
                    g.Children.Add(Build(defs[key],s,tracks));break;
                case "ellipse":case "circle":shape=new EllipseGeometry(new Point(cx,cy),rx,ry);break;
                case "rect":shape=new RectangleGeometry(new Rect(D(x,"x"),D(x,"y"),D(x,"width"),D(x,"height")),rx,ry);break;
                case "path":shape=Geometry.Parse(A(x,"d"));break;
                case "text":
                    var label=new FormattedText(x.Value,Inv,FlowDirection.LeftToRight,
                        new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,FontWeights.ExtraBold,FontStretches.Normal),
                        D(x,"font-size"),Paint("#152848"),1.0);
                    shape=label.BuildGeometry(new Point(D(x,"x")-label.Width/2,D(x,"y")-label.Baseline));
                    s.Fill="#152848";s.Stroke="none";break;
            }
            GeometryDrawing item=null;
            if(shape!=null){
                Pen pen=null;
                if(s.Stroke!="none"){
                    var cap=s.Cap=="butt"?PenLineCap.Flat:PenLineCap.Round;
                    pen=new Pen(Paint(s.Stroke),s.Thickness){StartLineCap=cap,EndLineCap=cap,DashCap=cap,LineJoin=PenLineJoin.Round};
                    if(x.Attribute("stroke-dasharray")!=null)
                        pen.DashStyle=new DashStyle(ListOf(A(x,"stroke-dasharray")).Select(d=>d/s.Thickness),0);
                }
                item=new GeometryDrawing(Paint(s.Fill,D(x,"fill-opacity",1)),pen,shape);
                g.Children.Add(item);
            }
            int count=tracks.Count;
            foreach(var ch in x.Elements()){
                string name=ch.Name.LocalName;
                if(name=="animateTransform"||name=="animate")AddTrack(ch,g,item,tracks);
                else g.Children.Add(Build(ch,s,tracks));
            }
            if(count==tracks.Count && g.CanFreeze)g.Freeze();
            return g;
        }
        // The source SVG uses the same cubic Bezier easing on each spline.
        static double Ease(double p){
            double a=0,b=1;
            for(int i=0;i<12;i++){
                double u=(a+b)/2;
                if(u*(1.26+u*(-.78+.52*u))<p)a=u;else b=u;
            }
            double t=(a+b)*.5;return t*t*(3-2*t);
        }
        static void AddTrack(XElement x,DrawingGroup g,GeometryDrawing item,List<Action<double,double>> tracks){
            double dur=N(A(x,"dur").TrimEnd('s'));
            string attr=A(x,"attributeName"),type=A(x,"type");
            string[] raw=A(x,"values").Split(';');
            double[] times=x.Attribute("keyTimes")==null?Enumerable.Range(0,raw.Length).Select(i=>(double)i/(raw.Length-1)).ToArray():A(x,"keyTimes").Split(';').Select(N).ToArray();
            bool spline=A(x,"calcMode")=="spline";
            var values=raw.Select(v=>{
                if(attr!="fill")return ListOf(v);
                var c=ToColor(v);return new double[]{c.R,c.G,c.B};
            }).ToArray();
            double[] cur=new double[values[0].Length];
            var matrix=new MatrixTransform();
            var paint=new SolidColorBrush();
            if(attr=="transform")g.Transform=matrix;
            if(attr=="fill")item.Brush=paint;
            tracks.Add((clock,phase)=>{
                double p=dur==12 ? phase/12 : clock%dur/dur;
                int i=0;while(i<times.Length-2&&times[i+1]<=p)i++;
                double f=Math.Max(0,Math.Min(1,(p-times[i])/(times[i+1]-times[i])));
                if(spline)f=Ease(f);
                for(int j=0;j<cur.Length;j++)cur[j]=values[i][j]+(values[i+1][j]-values[i][j])*f;
                switch(attr){
                    case "opacity":g.Opacity=Math.Min(1,Math.Max(0,cur[0]));break;
                    case "transform":matrix.Matrix=MatrixFor(type,cur);break;
                    case "stroke-dashoffset":item.Pen.DashStyle.Offset=cur[0]/item.Pen.Thickness;break;
                    case "rx":((EllipseGeometry)item.Geometry).RadiusX=cur[0];break;
                    case "fill":paint.Color=Color.FromRgb((byte)cur[0],(byte)cur[1],(byte)cur[2]);break;
                }
            });
        }
    }
}
