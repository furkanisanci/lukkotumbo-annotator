using LukkoTumbo.Core;

public static class V14CoreChecks
{
    public static int Run()
    {
        int count=0;void Test(string name,Action action){action();count++;Console.WriteLine("PASS V14 "+name);}
        void Check(bool ok){if(!ok)throw new Exception("V14 undo assertion failed");}
        ImageRecord Fixture()=>new(){DatasetSource="v14",SourceImageId="synthetic",Instances=[new(){ClassId=0,PolygonPoints=[new(.1,.1),new(.8,.1),new(.5,.8)]}]};
        Test("no-motion geometry snapshot does not swallow real Undo",()=>{var s=new EditSession(Fixture());Check(!s.CanUndo&&!s.CanRedo);s.Change(r=>r.Instances[0].ClassId=1);s.Change(r=>r.Instances[0].PolygonPoints=r.Instances[0].PolygonPoints.ToList());s.Undo();Check(s.Current.Instances[0].ClassId==0&&!s.Dirty&&!s.CanUndo&&s.CanRedo);});
        Test("no-op preserves redo and real new edit invalidates it",()=>{var s=new EditSession(Fixture());s.Change(r=>r.Instances[0].ClassId=1);s.Undo();s.Change(r=>r.Instances[0].ClassId=0);Check(s.CanRedo);s.Redo();Check(s.Current.Instances[0].ClassId==1);s.Undo();s.Change(r=>r.Instances[0].PolygonPoints[0]=new(.2,.2));Check(!s.CanRedo);});
        return count;
    }
}
