// Adapted from the supplied legacy AnnotationEditor: Avalonia rendering, image-space
// FitImage/zoom/pan and pointer capture retained; rectangle mutations replaced by polygons.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using LukkoTumbo.Core;
using Annotator.ViewModels;

namespace Annotator.Views;
public sealed class AnnotationEditor : Control
{
    public WorkspaceViewModel? Workspace { get; set; }
    public Bitmap? CurrentImage { get; private set; }
    Bitmap? rawOverlay;
    string rawOverlayPath="";
    public bool ShowRawMask { get; set; }=false;
    public Viewport View { get; }=new();
    public bool ShowMasks { get; set; }=true;
    public bool ShowBoxes { get; set; }=true;
    public double MaskOpacity { get; set; }=.30;
    public bool IsInteracting => Mode=="polygon" || vertex>=0 || boxStart!=null || panning;
    string mode="select";
    public string Mode { get=>mode;set{mode=value;StateChanged?.Invoke();} }
    public event Action? StateChanged;
    public event Action<double[]>? BoxRequested;
    readonly List<NPoint> drawing=[];
    List<NPoint>? preview;
    int vertex=-1;
    bool panning;
    Point lastPan;
    NPoint? boxStart,boxEnd;
    bool fitPending=true;
    public AnnotationEditor(){Focusable=true;ClipToBounds=true;}
    public void ClearImage()
    {rawOverlay?.Dispose();rawOverlay=null;rawOverlayPath="";CurrentImage?.Dispose();CurrentImage=null;CancelDrawing();InvalidateVisual();}
    public void OpenImage(string file)
    {
        Bitmap next;using(var stream=File.OpenRead(file))next=WriteableBitmap.Decode(stream);
        rawOverlay?.Dispose();rawOverlay=null;rawOverlayPath="";
        CurrentImage?.Dispose();CurrentImage=next;
        CancelDrawing();vertex=-1;panning=false;fitPending=true;FitImage();InvalidateVisual();
    }
    public void FitImage()
    {if(CurrentImage!=null&&Bounds.Width>0&&Bounds.Height>0){View.Fit(Bounds.Width,Bounds.Height,CurrentImage.PixelSize.Width,CurrentImage.PixelSize.Height);fitPending=false;}InvalidateVisual();}
    protected override void OnSizeChanged(SizeChangedEventArgs e){base.OnSizeChanged(e);if(fitPending)FitImage();}
    public void BeginPolygon(){Mode="polygon";drawing.Clear();Focus();Workspace?.Message("Click vertices; Enter or click first vertex to close; Esc cancels");InvalidateVisual();}
    public void AddVertex(NPoint point)
    {if(Mode!="polygon"||!double.IsFinite(point.X)||!double.IsFinite(point.Y)||point.X<0||point.X>1||point.Y<0||point.Y>1)throw new InvalidOperationException("Invalid polygon drawing vertex");drawing.Add(point);InvalidateVisual();}
    public void CancelDrawing(){drawing.Clear();preview=null;vertex=-1;boxStart=null;boxEnd=null;Mode="select";InvalidateVisual();}
    public void ClosePolygon()
    {
        if(Workspace?.Session==null)return;
        if(!Polygon.Valid(drawing)){Workspace.Message("Cannot close: polygon requires 3 distinct points and no self-intersection");return;}
        var points=drawing.ToList();var current=Workspace.Session.Current;
        int target=Workspace.SelectedIndex;
        if(target<0&&current.Instances.Count==1&&current.Instances[0].PolygonPoints.Count==0)target=0;
        if(target>=0&&target<current.Instances.Count&&current.Instances[target].PolygonPoints.Count==0)
        {Workspace.Edit(r=>{r.Instances[target].PolygonPoints=points;r.Instances[target].ReviewStatus="pending_review";});Workspace.SelectedIndex=target;}
        else {Workspace.Edit(r=>r.Instances.Add(new(){ClassId=Workspace.ActiveClass,PolygonPoints=points,ReviewStatus="pending_review"}));Workspace.SelectedIndex=Workspace.Session.Current.Instances.Count-1;}
        CancelDrawing();
    }
    NPoint Normal(Point p)
    {
        var result=View.ToNormalized(p.X,p.Y,CurrentImage!.PixelSize.Width,CurrentImage.PixelSize.Height);
        return new(Math.Clamp(result.X,0,1),Math.Clamp(result.Y,0,1));
    }
    bool Inside(Point p)
    {if(CurrentImage==null)return false;var q=View.ToNormalized(p.X,p.Y,CurrentImage.PixelSize.Width,CurrentImage.PixelSize.Height);return q.X>=0&&q.X<=1&&q.Y>=0&&q.Y<=1;}
    int HitVertex(IReadOnlyList<NPoint> points,Point screen)
    {
        if(CurrentImage==null)return -1;
        for(int i=0;i<points.Count;i++){var p=View.ToScreen(points[i],CurrentImage.PixelSize.Width,CurrentImage.PixelSize.Height);if(Math.Pow(p.X-screen.X,2)+Math.Pow(p.Y-screen.Y,2)<=100)return i;}return -1;
    }
    static bool Contains(IReadOnlyList<NPoint> points,NPoint p)
    {
        bool inside=false;
        for(int i=0,j=points.Count-1;i<points.Count;j=i++)
            if((points[i].Y>p.Y)!=(points[j].Y>p.Y)&&p.X<(points[j].X-points[i].X)*(p.Y-points[i].Y)/(points[j].Y-points[i].Y)+points[i].X)inside=!inside;
        return inside;
    }
    public override void Render(DrawingContext context)
    {
        context.FillRectangle(new SolidColorBrush(Color.Parse("#101820")),new Rect(Bounds.Size));
        if(CurrentImage==null)return;
        double w=CurrentImage.PixelSize.Width,h=CurrentImage.PixelSize.Height;
        var transform=Matrix.CreateScale(View.Zoom,View.Zoom)*Matrix.CreateTranslation(View.PanX,View.PanY);
        using(context.PushTransform(transform))
        {
            context.DrawImage(CurrentImage,new Rect(0,0,w,h));
            var instances=Workspace?.Session?.Current.Instances;
            var selectedInstance=instances!=null&&Workspace!.SelectedIndex>=0&&Workspace.SelectedIndex<instances.Count?instances[Workspace.SelectedIndex]:instances?.FirstOrDefault(i=>i.AdditionalMetadata?.ContainsKey("raw_overlay")==true);
            var overlayPath=selectedInstance?.AdditionalMetadata?.TryGetValue("raw_overlay",out var overlayValue)==true?overlayValue.GetString()??"":"";
            if(overlayPath!=rawOverlayPath)
            {
                rawOverlay?.Dispose();rawOverlay=null;rawOverlayPath=overlayPath;
                if(overlayPath!="")try
                {
                    using var stream=File.OpenRead(Workspace!.Paths.Read(overlayPath));
                    var bitmap=WriteableBitmap.Decode(stream);
                    if(bitmap.PixelSize==CurrentImage.PixelSize)rawOverlay=bitmap;else bitmap.Dispose();
                }
                catch(IOException){ /* Invalid/missing paths never bypass PathPolicy. */ }
            }
            if(ShowRawMask&&rawOverlay!=null)context.DrawImage(rawOverlay,new Rect(0,0,w,h));
            if(instances!=null)
            {
                for(int i=0;i<instances.Count;i++)
                {
                    var obj=instances[i];bool selected=i==Workspace!.SelectedIndex;
                    var points=selected&&preview!=null?preview:obj.PolygonPoints;
                    var color=Color.Parse("#77AAA5");
                    var stroke=new Pen(new SolidColorBrush(selected?Colors.White:color),(selected?2.5:1.5)/View.Zoom);
                    if(ShowBoxes&&obj.BoxPrompt.Length==4)
                    {var b=obj.BoxPrompt;context.DrawRectangle(null,new Pen(Brushes.Gold,1.5/View.Zoom),new Rect(b[0],b[1],b[2]-b[0],b[3]-b[1]));}
                    if(points.Count>=3)
                    {
                        var geometry=new StreamGeometry();using(var g=geometry.Open())
                        {g.BeginFigure(new Point(points[0].X*w,points[0].Y*h),true);foreach(var point in points.Skip(1))g.LineTo(new Point(point.X*w,point.Y*h));g.EndFigure(true);}
                        if(ShowMasks)context.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(255*Math.Clamp(MaskOpacity,0,1)*(selected?1:.4)),color.R,color.G,color.B)),stroke,geometry);
                        if(ShowBoxes)
                        {var b=Polygon.Bounds(points);context.DrawRectangle(null,new Pen(new SolidColorBrush(color),1/View.Zoom),new Rect(b[0]*w,b[1]*h,(b[2]-b[0])*w,(b[3]-b[1])*h));}
                        if(selected&&ShowMasks)foreach(var point in points)context.DrawEllipse(Brushes.White,stroke,new Point(point.X*w,point.Y*h),4.5/View.Zoom,4.5/View.Zoom);
                    }
                    else if(obj.BoxPrompt.Length==4&&ShowBoxes)
                    {var b=obj.BoxPrompt;context.DrawRectangle(null,stroke,new Rect(b[0],b[1],b[2]-b[0],b[3]-b[1]));}
                }
            }
            for(int i=0;i<drawing.Count;i++)
            {var p=drawing[i];context.DrawEllipse(Brushes.White,null,new Point(p.X*w,p.Y*h),3/View.Zoom,3/View.Zoom);if(i>0)context.DrawLine(new Pen(Brushes.White,1.5/View.Zoom),new Point(drawing[i-1].X*w,drawing[i-1].Y*h),new Point(p.X*w,p.Y*h));}
            if(boxStart!=null&&boxEnd!=null)
                context.DrawRectangle(null,new Pen(Brushes.White,2/View.Zoom),new Rect(new Point(Math.Min(boxStart.X,boxEnd.X)*w,Math.Min(boxStart.Y,boxEnd.Y)*h),new Point(Math.Max(boxStart.X,boxEnd.X)*w,Math.Max(boxStart.Y,boxEnd.Y)*h)));
        }
    }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);Focus();if(CurrentImage==null||Workspace?.Session==null)return;
        var props=e.GetCurrentPoint(this).Properties;var screen=e.GetPosition(this);
        if(props.IsRightButtonPressed||props.IsMiddleButtonPressed){panning=true;lastPan=screen;e.Pointer.Capture(this);e.Handled=true;return;}
        if(!props.IsLeftButtonPressed||!Inside(screen))return;
        var p=Normal(screen);
        if(Mode=="polygon")
        {if(drawing.Count>=3&&HitVertex([drawing[0]],screen)==0)ClosePolygon();else AddVertex(p);InvalidateVisual();e.Handled=true;return;}
        if(Mode=="sam-box"){boxStart=p;boxEnd=p;e.Pointer.Capture(this);StateChanged?.Invoke();e.Handled=true;return;}
        var list=Workspace.Session.Current.Instances;
        int selected=Workspace.SelectedIndex;
        if(selected>=0&&selected<list.Count&&list[selected].PolygonPoints.Count>=3)
        {
            var points=list[selected].PolygonPoints;int hit=HitVertex(points,screen);
            if(hit>=0)
            {
                if(e.KeyModifiers.HasFlag(KeyModifiers.Alt))
                {if(points.Count<=3){Workspace.Message("A polygon must retain at least 3 vertices");return;}var updated=points.ToList();updated.RemoveAt(hit);if(Polygon.Valid(updated))Workspace.Edit(r=>r.Instances[selected].PolygonPoints=updated);InvalidateVisual();return;}
                vertex=hit;preview=points.ToList();e.Pointer.Capture(this);StateChanged?.Invoke();e.Handled=true;return;
            }
            if(e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                double best=double.MaxValue;int edge=0;
                for(int i=0;i<points.Count;i++)
                {var a=points[i];var b=points[(i+1)%points.Count];double dx=b.X-a.X,dy=b.Y-a.Y;double t=Math.Clamp(((p.X-a.X)*dx+(p.Y-a.Y)*dy)/Math.Max(1e-16,dx*dx+dy*dy),0,1);double d=Math.Pow(p.X-a.X-t*dx,2)+Math.Pow(p.Y-a.Y-t*dy,2);if(d<best){best=d;edge=i;}}
                var updated=points.ToList();updated.Insert(edge+1,p);
                if(Polygon.Valid(updated))Workspace.Edit(r=>r.Instances[selected].PolygonPoints=updated);else Workspace.Message("Vertex insertion would make an invalid polygon");InvalidateVisual();return;
            }
        }
        Workspace.SelectedIndex=-1;
        for(int i=list.Count-1;i>=0;i--)
        {
            var o=list[i];bool hit=o.PolygonPoints.Count>=3&&Contains(o.PolygonPoints,p);
            if(o.PolygonPoints.Count==0&&o.BoxPrompt.Length==4){var b=o.BoxPrompt;double x=p.X*CurrentImage.PixelSize.Width,y=p.Y*CurrentImage.PixelSize.Height;hit=x>=b[0]&&x<=b[2]&&y>=b[1]&&y<=b[3];}
            if(hit){Workspace.SelectedIndex=i;Workspace.ActiveClass=o.ClassId;break;}
        }
        Workspace.Message(Workspace.SelectedIndex<0?"No instance selected":"Selected instance "+(Workspace.SelectedIndex+1));InvalidateVisual();e.Handled=true;
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);var screen=e.GetPosition(this);
        if(panning){var d=screen-lastPan;View.PanX+=d.X;View.PanY+=d.Y;lastPan=screen;InvalidateVisual();return;}
        if(CurrentImage==null)return;
        if(vertex>=0&&preview!=null){preview[vertex]=Normal(screen);InvalidateVisual();}
        if(boxStart!=null){boxEnd=Normal(screen);InvalidateVisual();}
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if(panning){panning=false;e.Pointer.Capture(null);return;}
        if(vertex>=0&&preview!=null&&Workspace?.Session!=null)
        {var points=preview.ToList();int selected=Workspace.SelectedIndex;if(Polygon.Valid(points))Workspace.Edit(r=>r.Instances[selected].PolygonPoints=points);else Workspace.Message("Invalid vertex move rejected; previous geometry retained");}
        vertex=-1;preview=null;
        var start=boxStart;var end=boxEnd;boxStart=null;boxEnd=null;e.Pointer.Capture(null);StateChanged?.Invoke();InvalidateVisual();
        if(start!=null&&end!=null&&CurrentImage!=null)
        {double w=CurrentImage.PixelSize.Width,h=CurrentImage.PixelSize.Height;var b=new[]{Math.Min(start.X,end.X)*w,Math.Min(start.Y,end.Y)*h,Math.Max(start.X,end.X)*w,Math.Max(start.Y,end.Y)*h};if(b[2]-b[0]>=2&&b[3]-b[1]>=2){Mode="select";BoxRequested?.Invoke(b);}}
    }
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {base.OnPointerWheelChanged(e);if(CurrentImage==null)return;var p=e.GetPosition(this);View.Wheel(p.X,p.Y,e.Delta.Y);InvalidateVisual();e.Handled=true;}
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {base.OnPointerCaptureLost(e);vertex=-1;preview=null;panning=false;boxStart=null;boxEnd=null;StateChanged?.Invoke();InvalidateVisual();}
    protected override void OnKeyDown(KeyEventArgs e)
    {base.OnKeyDown(e);if(e.Key==Key.Enter){ClosePolygon();e.Handled=true;}if(e.Key==Key.Escape){CancelDrawing();e.Handled=true;}}
}
