namespace LukkoTumbo.Core;
public enum ResizeHandle { NorthWest, North, NorthEast, East, SouthEast, South, SouthWest, West }
public static class PolygonResize
{
    public static bool TryTransform(IReadOnlyList<NPoint> points,ResizeHandle handle,double dx,double dy,int width,int height,out List<NPoint> transformed,double minimumWidthPixels=2,double minimumHeightPixels=2)
    {
        transformed=points.ToList();
        if(!Polygon.Valid(points)||width<=0||height<=0||!double.IsFinite(dx)||!double.IsFinite(dy)||!double.IsFinite(minimumWidthPixels)||!double.IsFinite(minimumHeightPixels)||minimumWidthPixels<=0||minimumHeightPixels<=0)return false;
        var b=Polygon.Bounds(points);double l=b[0],t=b[1],r=b[2],bottom=b[3],ow=r-l,oh=bottom-t;
        if(ow<=1e-12||oh<=1e-12)return false;
        bool left=handle is ResizeHandle.NorthWest or ResizeHandle.West or ResizeHandle.SouthWest;
        bool right=handle is ResizeHandle.NorthEast or ResizeHandle.East or ResizeHandle.SouthEast;
        bool top=handle is ResizeHandle.NorthWest or ResizeHandle.North or ResizeHandle.NorthEast;
        bool down=handle is ResizeHandle.SouthWest or ResizeHandle.South or ResizeHandle.SouthEast;
        if(left)l+=dx;if(right)r+=dx;if(top)t+=dy;if(down)bottom+=dy;
        if(l<0||t<0||r>1||bottom>1||r<=l||bottom<=t||((left||right)&&(r-l)*width<minimumWidthPixels)||((top||down)&&(bottom-t)*height<minimumHeightPixels))return false;
        transformed=points.Select(p=>new NPoint(left||right?l+(p.X-b[0])*(r-l)/ow:p.X,top||down?t+(p.Y-b[1])*(bottom-t)/oh:p.Y)).ToList();
        return Polygon.Valid(transformed);
    }
}
