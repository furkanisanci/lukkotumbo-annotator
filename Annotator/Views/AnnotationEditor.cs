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
    public IReadOnlyList<ModelProposal> Proposals { get; set; } = [];
    public string SelectedProposal { get; set; } = "";
    public bool ShowYoloPolygon { get; set; }
    static readonly Color ProposalColor=Color.Parse("#FF6FD8");
    public bool IsInteracting => Mode=="polygon" || Mode=="label-box" || vertex>=0 || resizing!=null || movingBox || boxStart!=null || panning;
    public double MinimumResizeWidthPixels {get;set;}=2;
    public double MinimumResizeHeightPixels {get;set;}=2;
    ResizeHandle? resizing;
    List<NPoint>? resizeOriginal;
    string resizeInstanceId="";
    NPoint? resizePress;
    Point resizeScreenPress;
    bool resizeMoved;
    bool movingBox;
    bool editingBox;
    bool BoxDrawing => Mode is "sam-box" or "label-box";
    public void BeginLabel()
    {
        if (Workspace?.Session == null) return;
        if (Workspace.ActiveClass == 1 || Workspace.PotholeBoxMode)
        {
            CancelDrawing();
            Mode = "label-box";
            Focus();
            Workspace.Message("Drag to draw a bounding box. Escape cancels.");
        }
        else BeginPolygon();
    }

    static List<NPoint> EditPoints(SegmentationInstance instance) =>
        instance.GeometryType == "box" ? LabelGeometry.Rectangle(instance.LabelBox) : instance.PolygonPoints;
    string mode="select";
    public string Mode { get=>mode;set{mode=value;StateChanged?.Invoke();} }
    public event Action? StateChanged;
    public event Action<double[]>? BoxRequested;
    readonly List<NPoint> drawing=[];
    readonly Stack<NPoint> drawingRedo=[];
    IPointer? activePointer;
    public int DraftVertexCount=>drawing.Count;
    public bool CanUndo=>drawing.Count>0||vertex>=0||resizing!=null||movingBox||boxStart!=null||Workspace?.Session?.CanUndo==true;
    public bool CanRedo=>Mode=="polygon"?drawingRedo.Count>0:!IsInteracting&&Workspace?.Session?.CanRedo==true;
    public void UndoEdit()
    {
        if(vertex>=0||resizing!=null||movingBox||boxStart!=null){CancelDrawing();activePointer?.Capture(null);Workspace?.Message("Uncommitted pointer edit cancelled");return;}
        if(Mode=="polygon"&&drawing.Count>0){drawingRedo.Push(drawing[^1]);drawing.RemoveAt(drawing.Count-1);StateChanged?.Invoke();InvalidateVisual();return;}
        if(Mode=="polygon")CancelDrawing();Workspace?.Undo();
    }
    public void RedoEdit()
    {
        if(Mode=="polygon"&&drawingRedo.TryPop(out var point)){drawing.Add(point);StateChanged?.Invoke();InvalidateVisual();return;}
        if(IsInteracting)return;Workspace?.Redo();
    }
    List<NPoint>? preview;
    int vertex=-1;
    Point vertexPress;
    bool vertexMoved;
    bool panning;
    Point lastPan;
    NPoint? boxStart,boxEnd;
    bool fitPending=true;
    public AnnotationEditor(){Focusable=true;ClipToBounds=true;}
    public IReadOnlyList<int> HitCandidates(Point screen)
    {
        if(CurrentImage==null||Workspace?.Session==null)return [];
        var p=Normal(screen);var list=Workspace.Session.Current.Instances;
        double distance(IReadOnlyList<NPoint> points)
        {
            double best=double.MaxValue;
            for(int i=0;i<points.Count;i++)
            {var a=View.ToScreen(points[i],CurrentImage.PixelSize.Width,CurrentImage.PixelSize.Height);var b=View.ToScreen(points[(i+1)%points.Count],CurrentImage.PixelSize.Width,CurrentImage.PixelSize.Height);double dx=b.X-a.X,dy=b.Y-a.Y,t=Math.Clamp(((screen.X-a.X)*dx+(screen.Y-a.Y)*dy)/Math.Max(1e-16,dx*dx+dy*dy),0,1);best=Math.Min(best,Math.Sqrt(Math.Pow(screen.X-a.X-t*dx,2)+Math.Pow(screen.Y-a.Y-t*dy,2)));}return best;
        }
        return Enumerable.Range(0,list.Count).Select(i=>{var o=list[i];var points=EditPoints(o);bool vertexHit=points.Count>=3&&HitVertex(points,screen)>=0;bool edge=points.Count>=3&&distance(points)<=6;bool inside=points.Count>=3&&Contains(points,p);bool box=points.Count==0&&o.BoxPrompt.Length==4&&p.X*CurrentImage.PixelSize.Width>=o.BoxPrompt[0]&&p.X*CurrentImage.PixelSize.Width<=o.BoxPrompt[2]&&p.Y*CurrentImage.PixelSize.Height>=o.BoxPrompt[1]&&p.Y*CurrentImage.PixelSize.Height<=o.BoxPrompt[3];return (i,rank:vertexHit?0:edge?1:inside?2:box?3:9);}).Where(x=>x.rank<9).OrderBy(x=>x.rank).ThenByDescending(x=>x.i).Select(x=>x.i).ToList();
    }
    // Finished polygons keep priority; a proposal wins over the empty source box below it.
    public ModelProposal? ProposalAt(Point screen)
    {
        if(CurrentImage==null||Workspace?.Session==null)return null;
        var instances=Workspace.Session.Current.Instances;
        if(HitCandidates(screen).Any(i=>(instances[i].PolygonPoints.Count>=3||instances[i].GeometryType=="box")&&instances[i].InstanceId!=SelectedTarget))return null;
        var p=Normal(screen);double x=p.X*CurrentImage.PixelSize.Width,y=p.Y*CurrentImage.PixelSize.Height;
        return Proposals.Where(q=>Contains(q.Points(false),p)||x>=q.Box[0]&&x<=q.Box[2]&&y>=q.Box[1]&&y<=q.Box[3]).OrderBy(q=>(q.Box[2]-q.Box[0])*(q.Box[3]-q.Box[1])).FirstOrDefault();
    }
    string SelectedTarget=>Proposals.FirstOrDefault(p=>p.ProposalId==SelectedProposal) is {Source:ModelProposal.ManualObject} manual?manual.TargetInstanceId:"";
    public void SelectAt(Point screen,bool cycle=false)
    {if(Workspace==null)return;if(!cycle&&ProposalAt(screen) is {} proposal){Workspace.SelectedIndex=-1;Workspace.SelectProposal(proposal.ProposalId);Workspace.Message("Proposal selected: A accept, X reject, M switch polygon");StateChanged?.Invoke();InvalidateVisual();return;}Workspace.SelectProposal("");var hits=HitCandidates(screen);int index=hits.Count==0?-1:cycle?hits[(Math.Max(-1,hits.ToList().IndexOf(Workspace.SelectedIndex))+1)%hits.Count]:hits[0];Workspace.SelectedIndex=index;if(index>=0)Workspace.ActiveClass=Workspace.Session!.Current.Instances[index].ClassId;Workspace.Message(index<0?"No polygon selected":"Selected "+Workspace.Session!.Current.Instances[index].InstanceId);StateChanged?.Invoke();InvalidateVisual();}
    public void ClearImage()
    {Proposals=[];SelectedProposal="";rawOverlay?.Dispose();rawOverlay=null;rawOverlayPath="";CurrentImage?.Dispose();CurrentImage=null;CancelDrawing();InvalidateVisual();}
    public void OpenImage(string file)
    {
        Bitmap next;using(var stream=File.OpenRead(file))next=WriteableBitmap.Decode(stream);
        rawOverlay?.Dispose();rawOverlay=null;rawOverlayPath="";
        CurrentImage?.Dispose();CurrentImage=next;
        CancelDrawing();vertex=-1;panning=false;fitPending=true;FitImage();InvalidateVisual();
    }
    public void FitImage()
    {if(resizing!=null){CancelDrawing();activePointer?.Capture(null);}if(CurrentImage!=null&&Bounds.Width>0&&Bounds.Height>0){View.Fit(Bounds.Width,Bounds.Height,CurrentImage.PixelSize.Width,CurrentImage.PixelSize.Height);fitPending=false;}InvalidateVisual();}
    protected override void OnSizeChanged(SizeChangedEventArgs e){base.OnSizeChanged(e);if(resizing!=null){CancelDrawing();activePointer?.Capture(null);Workspace?.Message("Resize cancelled because the canvas size changed");}if(fitPending)FitImage();}
    public void BeginPolygon(){drawing.Clear();drawingRedo.Clear();Mode="polygon";Focus();Workspace?.Message("Click vertices; Enter closes; Ctrl+Z undoes a vertex; Esc cancels");InvalidateVisual();}
    public void AddVertex(NPoint point)
    {if(Mode!="polygon"||!double.IsFinite(point.X)||!double.IsFinite(point.Y)||point.X<0||point.X>1||point.Y<0||point.Y>1)throw new InvalidOperationException("Invalid polygon drawing vertex");drawing.Add(point);drawingRedo.Clear();StateChanged?.Invoke();InvalidateVisual();}
    public void CancelDrawing(){drawing.Clear();drawingRedo.Clear();preview=null;vertex=-1;resizing=null;resizeOriginal=null;resizePress=null;resizeMoved=movingBox=editingBox=false;boxStart=null;boxEnd=null;panning=false;Mode="select";InvalidateVisual();}
    public IReadOnlyDictionary<ResizeHandle,Point> ResizeHandles()
    {
        if(CurrentImage==null||Workspace?.Session==null||Workspace.SelectedIndex<0||Workspace.SelectedIndex>=Workspace.Session.Current.Instances.Count)return new Dictionary<ResizeHandle,Point>();
        var points=preview??EditPoints(Workspace.Session.Current.Instances[Workspace.SelectedIndex]);if(points.Count<3)return new Dictionary<ResizeHandle,Point>();
        var b=Polygon.Bounds(points);var a=View.ToScreen(new(b[0],b[1]),CurrentImage.PixelSize.Width,CurrentImage.PixelSize.Height);var z=View.ToScreen(new(b[2],b[3]),CurrentImage.PixelSize.Width,CurrentImage.PixelSize.Height);
        double l=a.X-12,t=a.Y-12,r=z.X+12,bottom=z.Y+12,x=(l+r)/2,y=(t+bottom)/2;
        return new Dictionary<ResizeHandle,Point>{{ResizeHandle.NorthWest,new(l,t)},{ResizeHandle.North,new(x,t)},{ResizeHandle.NorthEast,new(r,t)},{ResizeHandle.East,new(r,y)},{ResizeHandle.SouthEast,new(r,bottom)},{ResizeHandle.South,new(x,bottom)},{ResizeHandle.SouthWest,new(l,bottom)},{ResizeHandle.West,new(l,y)}};
    }
    public void ClosePolygon()
    {
        if(Workspace?.Session==null)return;
        if(!Polygon.Valid(drawing)){Workspace.Message("Cannot close: polygon requires 3 distinct points and no self-intersection");return;}
        var points=drawing.ToList();var current=Workspace.Session.Current;
        int target=Workspace.SelectedIndex;
        if(target<0&&current.Instances.Count==1&&ProposalReview.IsOpenBox(current.Instances[0]))target=0;
        if(target>=0&&target<current.Instances.Count&&current.Instances[target].ClassId==Workspace.ActiveClass&&current.Instances[target].PolygonPoints.Count==0)
        {
            Workspace.Edit(r=>LabelGeometry.SetPolygon(r.Instances[target],points,"manual"));
            Workspace.SelectedIndex=target;
        }
        else
        {
            var instance = new SegmentationInstance { ClassId = Workspace.ActiveClass };
            LabelGeometry.SetPolygon(instance,points,"manual");
            Workspace.Edit(r=>r.Instances.Add(instance));
            Workspace.SelectedIndex=Workspace.Session.Current.Instances.Count-1;
        }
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
                    var points=selected&&preview!=null?preview:EditPoints(obj);
                    var color=Color.Parse("#77AAA5");
                    var stroke=new Pen(new SolidColorBrush(selected?Colors.White:color),(selected?2.5:1.5)/View.Zoom);
                    if (obj.GeometryType == "box")
                    {
                        var bounds = Polygon.Bounds(points);
                        context.DrawRectangle(null,stroke,new Rect(bounds[0]*w,bounds[1]*h,(bounds[2]-bounds[0])*w,(bounds[3]-bounds[1])*h));
                        continue;
                    }
                    if(ShowBoxes&&obj.BoxPrompt.Length==4)
                    {var b=obj.BoxPrompt;context.DrawRectangle(null,new Pen(Brushes.Gold,1.5/View.Zoom),new Rect(b[0],b[1],b[2]-b[0],b[3]-b[1]));}
                    if(points.Count>=3)
                    {
                        var geometry=new StreamGeometry();using(var g=geometry.Open())
                        {g.BeginFigure(new Point(points[0].X*w,points[0].Y*h),true);foreach(var point in points.Skip(1))g.LineTo(new Point(point.X*w,point.Y*h));g.EndFigure(true);}
                        if(ShowMasks||selected)context.DrawGeometry(ShowMasks?new SolidColorBrush(Color.FromArgb((byte)(255*Math.Clamp(MaskOpacity,0,1)*(selected?1:.4)),color.R,color.G,color.B)):null,stroke,geometry);
                        if(ShowBoxes&&selected)
                        {var b=Polygon.Bounds(points);context.DrawRectangle(null,new Pen(new SolidColorBrush(color),1/View.Zoom),new Rect(b[0]*w,b[1]*h,(b[2]-b[0])*w,(b[3]-b[1])*h));}
                        if(selected)foreach(var point in points)context.DrawEllipse(Brushes.White,stroke,new Point(point.X*w,point.Y*h),4.5/View.Zoom,4.5/View.Zoom);
                    }
                    else if(obj.BoxPrompt.Length==4&&ShowBoxes)
                    {var b=obj.BoxPrompt;context.DrawRectangle(null,stroke,new Rect(b[0],b[1],b[2]-b[0],b[3]-b[1]));}
                }
            }
            DrawProposals(context,w,h);
            for(int i=0;i<drawing.Count;i++)
            {var p=drawing[i];context.DrawEllipse(Brushes.White,null,new Point(p.X*w,p.Y*h),3/View.Zoom,3/View.Zoom);if(i>0)context.DrawLine(new Pen(Brushes.White,1.5/View.Zoom),new Point(drawing[i-1].X*w,drawing[i-1].Y*h),new Point(p.X*w,p.Y*h));}
            if(boxStart!=null&&boxEnd!=null)
                context.DrawRectangle(null,new Pen(Brushes.White,2/View.Zoom),new Rect(new Point(Math.Min(boxStart.X,boxEnd.X)*w,Math.Min(boxStart.Y,boxEnd.Y)*h),new Point(Math.Max(boxStart.X,boxEnd.X)*w,Math.Max(boxStart.Y,boxEnd.Y)*h)));
        }
        DrawProposalLabels(context,w,h);
        var handles=ResizeHandles();
        if(handles.Count==8)
        {
            var pen=new Pen(new SolidColorBrush(Color.Parse("#75D3FF")),1);
            context.DrawRectangle(null,pen,new Rect(handles[ResizeHandle.NorthWest],handles[ResizeHandle.SouthEast]));
            foreach(var item in handles)context.DrawRectangle(Brushes.DarkSlateGray,pen,new Rect(item.Value.X-4,item.Value.Y-4,8,8));
        }
    }
    void DrawProposals(DrawingContext context,double w,double h)
    {
        foreach(var proposal in Proposals)
        {
            bool selected=proposal.ProposalId==SelectedProposal;
            var points=proposal.ClassId == 1 || Workspace?.PotholeBoxMode == true ? [] : proposal.Points(selected&&ShowYoloPolygon);
            var pen=new Pen(new SolidColorBrush(ProposalColor),(selected?3:1.8)/View.Zoom){DashStyle=new DashStyle([4,3],0)};
            if (points.Count < 3)
            {
                var box=proposal.Box;
                context.DrawRectangle(null,pen,new Rect(box[0],box[1],box[2]-box[0],box[3]-box[1]));
                continue;
            }
            var geometry=new StreamGeometry();using(var g=geometry.Open())
            {g.BeginFigure(new Point(points[0].X*w,points[0].Y*h),true);foreach(var point in points.Skip(1))g.LineTo(new Point(point.X*w,point.Y*h));g.EndFigure(true);}
            context.DrawGeometry(selected?new SolidColorBrush(Color.FromArgb(50,ProposalColor.R,ProposalColor.G,ProposalColor.B)):null,pen,geometry);
        }
    }
    void DrawProposalLabels(DrawingContext context,double w,double h)
    {
        var used=new List<Rect>();
        foreach(var proposal in Proposals.OrderBy(p=>p.ProposalId!=SelectedProposal))
        {
            string score(double? v)=>v?.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture)??"–";
            string text=ModelCatalog.ClassNames[proposal.ClassId]+" · "+(proposal.Source==ModelProposal.Yolo?"YOLO "+score(proposal.YoloScore)+" · SAM "+score(proposal.SamScore):"box · SAM "+score(proposal.SamScore));
            var label=new FormattedText(text,System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,Typeface.Default,11,Brushes.White);
            var corner=View.ToScreen(new(proposal.Box[0]/w,proposal.Box[1]/h),w,h);
            var place=new Point(Math.Clamp(corner.X,0,Math.Max(0,Bounds.Width-label.Width-6)),Math.Clamp(corner.Y-label.Height-4,0,Math.Max(0,Bounds.Height-label.Height-4)));
            var area=new Rect(place.X,place.Y,label.Width+6,label.Height+2);
            while(used.Any(r=>r.Intersects(area))&&area.Y>area.Height)area=area.Translate(new Vector(0,used.Where(r=>r.Intersects(area)).Min(r=>r.Y)-area.Bottom-1));
            used.Add(area);
            context.FillRectangle(new SolidColorBrush(Color.FromArgb((byte)(proposal.ProposalId==SelectedProposal?230:150),120,30,95)),area);
            context.DrawText(label,new Point(area.X+3,area.Y+1));
        }
    }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);Focus();if(CurrentImage==null||Workspace?.Session==null)return;
        activePointer=e.Pointer;
        var props=e.GetCurrentPoint(this).Properties;var screen=e.GetPosition(this);
        if(props.IsRightButtonPressed||props.IsMiddleButtonPressed){panning=true;lastPan=screen;e.Pointer.Capture(this);e.Handled=true;return;}
        if(!props.IsLeftButtonPressed)return;
        if(Mode=="select"&&!e.KeyModifiers.HasFlag(KeyModifiers.Control)&&!e.KeyModifiers.HasFlag(KeyModifiers.Alt)&&!e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            foreach(var h in ResizeHandles())if(Math.Abs(screen.X-h.Value.X)<=7&&Math.Abs(screen.Y-h.Value.Y)<=7)
            {
                resizing=h.Key;editingBox=Workspace.Session.Current.Instances[Workspace.SelectedIndex].GeometryType=="box";resizeOriginal=EditPoints(Workspace.Session.Current.Instances[Workspace.SelectedIndex]).ToList();resizeInstanceId=Workspace.Session.Current.Instances[Workspace.SelectedIndex].InstanceId;
                resizeScreenPress=screen;resizePress=View.ToNormalized(screen.X,screen.Y,CurrentImage.PixelSize.Width,CurrentImage.PixelSize.Height);resizeMoved=false;preview=resizeOriginal.ToList();e.Pointer.Capture(this);StateChanged?.Invoke();e.Handled=true;return;
            }
        }
        if(!Inside(screen)){if(Mode=="select"){Workspace.SelectedIndex=-1;Workspace.Message("No polygon selected");InvalidateVisual();}return;}
        var p=Normal(screen);
        if(Mode=="polygon")
        {if(drawing.Count>=3&&HitVertex([drawing[0]],screen)==0)ClosePolygon();else AddVertex(p);InvalidateVisual();e.Handled=true;return;}
        if(BoxDrawing){boxStart=p;boxEnd=p;e.Pointer.Capture(this);StateChanged?.Invoke();e.Handled=true;return;}
        var list=Workspace.Session.Current.Instances;
        if(e.KeyModifiers.HasFlag(KeyModifiers.Control)){SelectAt(screen,true);e.Handled=true;return;}
        int selected=Workspace.SelectedIndex;
        if(selected>=0&&selected<list.Count&&list[selected].PolygonPoints.Count>=3)
        {
            var points=list[selected].PolygonPoints;int hit=HitVertex(points,screen);
            if(hit>=0)
            {
                if(e.KeyModifiers.HasFlag(KeyModifiers.Alt))
                {if(points.Count<=3){Workspace.Message("A polygon must retain at least 3 vertices");return;}var updated=points.ToList();updated.RemoveAt(hit);if(Polygon.Valid(updated))Workspace.Edit(r=>r.Instances[selected].PolygonPoints=updated);InvalidateVisual();return;}
                vertex=hit;vertexPress=screen;vertexMoved=false;preview=points.ToList();e.Pointer.Capture(this);StateChanged?.Invoke();e.Handled=true;return;
            }
            if(e.KeyModifiers.HasFlag(KeyModifiers.Shift)&&HitCandidates(screen).Contains(selected))
            {
                double best=double.MaxValue;int edge=0;
                for(int i=0;i<points.Count;i++)
                {var a=points[i];var b=points[(i+1)%points.Count];double dx=b.X-a.X,dy=b.Y-a.Y;double t=Math.Clamp(((p.X-a.X)*dx+(p.Y-a.Y)*dy)/Math.Max(1e-16,dx*dx+dy*dy),0,1);double d=Math.Pow(p.X-a.X-t*dx,2)+Math.Pow(p.Y-a.Y-t*dy,2);if(d<best){best=d;edge=i;}}
                var updated=points.ToList();updated.Insert(edge+1,p);
                if(Polygon.Valid(updated))Workspace.Edit(r=>r.Instances[selected].PolygonPoints=updated);else Workspace.Message("Vertex insertion would make an invalid polygon");InvalidateVisual();return;
            }
        }
        SelectAt(screen);
        if (Workspace.SelectedIndex >= 0 && list[Workspace.SelectedIndex] is { GeometryType: "box" } selectedBox)
        {
            movingBox=editingBox=true;
            resizeInstanceId=selectedBox.InstanceId;
            resizeOriginal=EditPoints(selectedBox).ToList();
            preview=resizeOriginal.ToList();
            resizeScreenPress=screen;
            resizePress=p;
            resizeMoved=false;
            e.Pointer.Capture(this);
            StateChanged?.Invoke();
        }
        e.Handled=true;
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);var screen=e.GetPosition(this);
        if(panning){var d=screen-lastPan;View.PanX+=d.X;View.PanY+=d.Y;lastPan=screen;InvalidateVisual();return;}
        if(CurrentImage==null)return;
        if (movingBox && resizeOriginal != null && resizePress != null)
        {
            var delta=screen-resizeScreenPress;
            if(!resizeMoved && delta.X*delta.X+delta.Y*delta.Y<4)return;
            var p=View.ToNormalized(screen.X,screen.Y,CurrentImage.PixelSize.Width,CurrentImage.PixelSize.Height);
            var b=Polygon.Bounds(resizeOriginal);
            double dx=Math.Clamp(p.X-resizePress.X,-b[0],1-b[2]), dy=Math.Clamp(p.Y-resizePress.Y,-b[1],1-b[3]);
            preview=LabelGeometry.Rectangle([b[0]+dx,b[1]+dy,b[2]+dx,b[3]+dy]);
            resizeMoved=true;
            InvalidateVisual();
            return;
        }
        if(resizing is {} handle&&resizeOriginal!=null&&resizePress!=null)
        {
            var delta=screen-resizeScreenPress;if(!resizeMoved&&delta.X*delta.X+delta.Y*delta.Y<4)return;
            var p=View.ToNormalized(screen.X,screen.Y,CurrentImage.PixelSize.Width,CurrentImage.PixelSize.Height);
            if(PolygonResize.TryTransform(resizeOriginal,handle,p.X-resizePress.X,p.Y-resizePress.Y,CurrentImage.PixelSize.Width,CurrentImage.PixelSize.Height,out var next,MinimumResizeWidthPixels,MinimumResizeHeightPixels)){preview=next;resizeMoved=true;}
            else Workspace?.Message("Resize constrained: remain inside image, retain minimum dimensions and valid geometry");
            InvalidateVisual();return;
        }
        if(vertex>=0&&preview!=null){var delta=screen-vertexPress;if(!vertexMoved&&delta.X*delta.X+delta.Y*delta.Y<4)return;vertexMoved=true;preview[vertex]=Normal(screen);InvalidateVisual();}
        if(boxStart!=null){boxEnd=Normal(screen);InvalidateVisual();}
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if(resizing!=null || movingBox)
        {
            if(resizeMoved&&preview!=null&&Workspace?.Session!=null){var points=preview.ToList();int index=Workspace.Session.Current.Instances.FindIndex(i=>i.InstanceId==resizeInstanceId);if(index>=0&&Polygon.Valid(points))Workspace.Edit(r=>
                {
                    var instance=r.Instances[index];
                    if(editingBox)LabelGeometry.SetBox(instance,Polygon.Bounds(points),"manual");
                    else instance.PolygonPoints=points;
                });}
            resizing=null;resizeOriginal=null;resizePress=null;resizeMoved=movingBox=editingBox=false;preview=null;e.Pointer.Capture(null);StateChanged?.Invoke();InvalidateVisual();return;
        }
        if(panning){panning=false;e.Pointer.Capture(null);return;}
        if(vertex>=0&&vertexMoved&&preview!=null&&Workspace?.Session!=null)
        {var points=preview.ToList();int selected=Workspace.SelectedIndex;if(Polygon.Valid(points))Workspace.Edit(r=>r.Instances[selected].PolygonPoints=points);else Workspace.Message("Invalid vertex move rejected; previous geometry retained");}
        vertex=-1;preview=null;
        var start=boxStart;var end=boxEnd;boxStart=null;boxEnd=null;e.Pointer.Capture(null);StateChanged?.Invoke();InvalidateVisual();
        if(start!=null&&end!=null&&CurrentImage!=null)
        {double w=CurrentImage.PixelSize.Width,h=CurrentImage.PixelSize.Height;var b=new[]{Math.Min(start.X,end.X)*w,Math.Min(start.Y,end.Y)*h,Math.Max(start.X,end.X)*w,Math.Max(start.Y,end.Y)*h};if(b[2]-b[0]>=2&&b[3]-b[1]>=2)
            {
                bool label=Mode=="label-box";
                Mode="select";
                if(label && Workspace?.Session != null)
                {
                    var instance=new SegmentationInstance{ClassId=Workspace.ActiveClass};
                    LabelGeometry.SetBox(instance,LabelGeometry.Normalize(b,Workspace.Session.Current),"manual");
                    Workspace.Edit(r=>r.Instances.Add(instance));
                    Workspace.SelectedIndex=Workspace.Session.Current.Instances.Count-1;
                    StateChanged?.Invoke();
                }
                else BoxRequested?.Invoke(b);
            }}
    }
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {base.OnPointerWheelChanged(e);if(CurrentImage==null||resizing!=null)return;var p=e.GetPosition(this);View.Wheel(p.X,p.Y,e.Delta.Y);InvalidateVisual();e.Handled=true;}
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {base.OnPointerCaptureLost(e);vertex=-1;resizing=null;resizeOriginal=null;resizePress=null;resizeMoved=movingBox=editingBox=false;preview=null;panning=false;boxStart=null;boxEnd=null;StateChanged?.Invoke();InvalidateVisual();}
    protected override void OnKeyDown(KeyEventArgs e)
    {base.OnKeyDown(e);if(e.Key==Key.Enter){ClosePolygon();e.Handled=true;}if(e.Key==Key.Escape){CancelDrawing();e.Handled=true;}}
}
