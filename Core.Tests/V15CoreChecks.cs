using LukkoTumbo.Core;

public static class V15CoreChecks
{
    public static int Run()
    {
        int count=0;
        void Test(string name,Action action){action();count++;Console.WriteLine("PASS V15 "+name);}
        void Check(bool ok){if(!ok)throw new Exception("V15 resize assertion failed");}
        List<NPoint> points=[new(.2,.2),new(.8,.2),new(.65,.8),new(.4,.6)];
        bool Near(double x,double y)=>Math.Abs(x-y)<1e-10;
        foreach(var handle in Enum.GetValues<ResizeHandle>())Test("anchored proportional "+handle,()=>{
            Check(PolygonResize.TryTransform(points,handle,.03,.04,1000,600,out var next));
            var before=Polygon.Bounds(points);var after=Polygon.Bounds(next);
            bool left=handle is ResizeHandle.West or ResizeHandle.NorthWest or ResizeHandle.SouthWest;
            bool right=handle is ResizeHandle.East or ResizeHandle.NorthEast or ResizeHandle.SouthEast;
            bool top=handle is ResizeHandle.North or ResizeHandle.NorthWest or ResizeHandle.NorthEast;
            bool down=handle is ResizeHandle.South or ResizeHandle.SouthWest or ResizeHandle.SouthEast;
            Check(Near(after[0],before[0]+(left?.03:0))&&Near(after[2],before[2]+(right?.03:0))&&Near(after[1],before[1]+(top?.04:0))&&Near(after[3],before[3]+(down?.04:0)));
            for(int i=0;i<points.Count;i++)Check(Near((points[i].X-before[0])/(before[2]-before[0]),(next[i].X-after[0])/(after[2]-after[0]))&&Near((points[i].Y-before[1])/(before[3]-before[1]),(next[i].Y-after[1])/(after[3]-after[1])));
        });
        foreach(var invalid in new[]{(ResizeHandle.West,-.3,0d),(ResizeHandle.East,.3,0d),(ResizeHandle.North,0d,-.3),(ResizeHandle.South,0d,.3),(ResizeHandle.West,.61,0d),(ResizeHandle.West,.5999,0d),(ResizeHandle.South,0d,double.NaN)})Test("reject boundary collapse nonfinite "+invalid,()=>Check(!PolygonResize.TryTransform(points,invalid.Item1,invalid.Item2,invalid.Item3,1000,600,out _)));
        Test("invalid original polygon rejected",()=>Check(!PolygonResize.TryTransform([new(0,0),new(1,1),new(0,1),new(1,0)],ResizeHandle.East,.01,0,100,100,out _)));
        Test("undo restores identity and raw provenance",()=>{
            var record=new ImageRecord{Instances=[new(){InstanceId="stable",ClassId=1,PolygonPoints=points,BoxPrompt=[10,20,30,40]}]};var session=new EditSession(record);
            PolygonResize.TryTransform(points,ResizeHandle.East,.03,0,1000,600,out var next);session.Change(r=>r.Instances[0].PolygonPoints=next);Check(session.Dirty&&session.Current.Instances[0].InstanceId=="stable"&&session.Current.Instances[0].BoxPrompt.SequenceEqual(record.Instances[0].BoxPrompt));session.Undo();Check(!session.Dirty&&session.Current.Instances[0].PolygonPoints.SequenceEqual(points));session.Redo();Check(session.Current.Instances[0].PolygonPoints.SequenceEqual(next));
        });
        Test("accept committed snapshot retains undo redo and revision metadata",()=>{
            var record=new ImageRecord{DatasetSource="v151",SourceImageId="adopt",Instances=[new(){ClassId=0,PolygonPoints=points}]};var session=new EditSession(record);
            session.Change(r=>r.Instances[0].ClassId=1);var committed=JsonData.Copy(session.Current);committed.AnnotationVersion=4;session.AcceptSaved(committed);
            Check(!session.Dirty&&session.CanUndo);session.Undo();Check(session.Dirty&&session.Current.Instances[0].ClassId==0&&session.Current.AnnotationVersion==4);session.Redo();Check(!session.Dirty&&session.Current.Instances[0].ClassId==1&&session.Current.AnnotationVersion==4);
        });
        return count;
    }
}
