using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace Hermes.Core
{
    // Exact closest features on the triangulation: point-face, edge-edge or
    // an edge crossing a face. Box distance is only a pruning bound.
    internal sealed class MeshClearance
    {
        private struct Facet
        {
            internal Vector3 A,B,C,Low,High;
            internal Facet(Vector3 a,Vector3 b,Vector3 c)
            {
                A=a;B=b;C=c;Low=Vector3.Min(a,Vector3.Min(b,c));High=Vector3.Max(a,Vector3.Max(b,c));
            }
        }
        private sealed class Node
        {
            internal readonly Vector3 Low,High;
            internal readonly int From,To;
            internal readonly Node Left,Right;
            internal Node(Facet[] items,int from,int to,CancellationToken stop)
            {
                stop.ThrowIfCancellationRequested();
                From=from;To=to;
                Low=items[from].Low;High=items[from].High;
                for(int i=from+1;i<to;i++){Low=Vector3.Min(Low,items[i].Low);High=Vector3.Max(High,items[i].High);}
                if(to-from<=6)return;
                Vector3 d=High-Low;
                var axis=d.X>d.Y && d.X>d.Z?Vector3.UnitX:d.Z>d.Y?Vector3.UnitZ:Vector3.UnitY;
                int mid=(from+to)/2;
                Array.Sort(items,from,to-from,Comparer<Facet>.Create((a,b)=>
                    Vector3.Dot(axis,a.Low+a.High).CompareTo(Vector3.Dot(axis,b.Low+b.High))));
                Left=new Node(items,from,mid,stop);Right=new Node(items,mid,to,stop);
            }
        }
        private static Facet[] Triangles(StudyPart part)
        {
            var faces=new Facet[part.Indices.Length/3];
            for(int i=0;i<faces.Length;i++)
                faces[i]=new Facet(part.Points[part.Indices[3*i]],part.Points[part.Indices[3*i+1]],part.Points[part.Indices[3*i+2]]);
            return faces;
        }
        internal Vector3 First {get;private set;}
        internal Vector3 Second {get;private set;}
        internal float Distance {get{return (float)Math.Sqrt(best);}}
        private float best=float.PositiveInfinity;
        private readonly Facet[] a,b;
        private readonly CancellationToken token;
        private int visits;

        internal MeshClearance(StudyPart first,StudyPart second,CancellationToken stop)
        {
            token=stop;stop.ThrowIfCancellationRequested();
            a=Triangles(first);b=Triangles(second);
            Visit(new Node(a,0,a.Length,stop),new Node(b,0,b.Length,stop));
        }
        private static float LowerBound(Vector3 low,Vector3 high,Vector3 otherLow,Vector3 otherHigh)
        {
            return Vector3.Max(Vector3.Zero,Vector3.Max(low-otherHigh,otherLow-high)).LengthSquared();
        }
        private void Visit(Node p,Node q)
        {
            if((++visits&63)==0)token.ThrowIfCancellationRequested();
            if(best<=1e-12f || LowerBound(p.Low,p.High,q.Low,q.High)>=best)return;
            if(p.Left==null && q.Left==null)
            {
                for(int i=p.From;i<p.To;i++)for(int j=q.From;j<q.To;j++)
                {
                    if(LowerBound(a[i].Low,a[i].High,b[j].Low,b[j].High)<best)Pair(a[i],b[j]);
                    if(best<=1e-12f)return;
                }
                return;
            }
            bool split=p.Left!=null && (q.Left==null || p.To-p.From>=q.To-q.From);
            Node first=split?p.Left:q.Left,second=split?p.Right:q.Right,other=split?q:p;
            if(LowerBound(first.Low,first.High,other.Low,other.High)>LowerBound(second.Low,second.High,other.Low,other.High))
            {Node swap=first;first=second;second=swap;}
            if(split){Visit(first,q);Visit(second,q);}
            else {Visit(p,first);Visit(p,second);}
        }
        private void Offer(Vector3 from,Vector3 to)
        {
            float square=(from-to).LengthSquared();
            if(square<best){First=from;Second=to;best=square;}
        }
        private static float Clamp(float x){return Math.Min(1f,Math.Max(0f,x));}
        private void EdgeEdge(Vector3 x,Vector3 y,Vector3 u,Vector3 v)
        {
            Vector3 d=y-x,e=v-u,w=x-u;
            float dd=d.LengthSquared(),ee=e.LengthSquared(),de=Vector3.Dot(d,e),dw=Vector3.Dot(d,w),ew=Vector3.Dot(e,w);
            if(dd<1e-14f){Offer(x,ee<1e-14f?u:u+e*Clamp(ew/ee));return;}
            if(ee<1e-14f){Offer(x+d*Clamp(-dw/dd),u);return;}
            float det=dd*ee-de*de;
            float t=det>1e-12f ? Clamp((de*ew-ee*dw)/det):0;
            float s=(t*de+ew)/ee;
            if(s<0){s=0;t=Clamp(-dw/dd);}
            else if(s>1){s=1;t=Clamp((de-dw)/dd);}
            Offer(x+t*d,u+s*e);
        }
        private static bool Interior(Facet f,Vector3 n,Vector3 x)
        {
            return Vector3.Dot(n,Vector3.Cross(f.B-f.A,x-f.A))>=0 &&
                   Vector3.Dot(n,Vector3.Cross(f.C-f.B,x-f.B))>=0 &&
                   Vector3.Dot(n,Vector3.Cross(f.A-f.C,x-f.C))>=0;
        }
        private void FaceTest(Facet f,Vector3 a0,Vector3 a1,bool reverse)
        {
            Vector3 normal=Vector3.Cross(f.B-f.A,f.C-f.A);
            float n=normal.LengthSquared();if(n<1e-15f)return;
            float x=Vector3.Dot(normal,a0-f.A),y=Vector3.Dot(normal,a1-f.A);
            if(x*y<0)
            {
                var hit=a0+(a1-a0)*(x/(x-y));
                if(Interior(f,normal,hit)){Offer(hit,hit);return;}
            }
            Vector3 p=a0-normal*(x/n);
            if(!Interior(f,normal,p))return;
            if(reverse)Offer(p,a0);else Offer(a0,p);
        }
        private void Pair(Facet first,Facet second)
        {
            FaceTest(first,second.A,second.B,true);FaceTest(first,second.B,second.C,true);FaceTest(first,second.C,second.A,true);
            FaceTest(second,first.A,first.B,false);FaceTest(second,first.B,first.C,false);FaceTest(second,first.C,first.A,false);
            EdgeEdge(first.A,first.B,second.A,second.B);EdgeEdge(first.A,first.B,second.B,second.C);EdgeEdge(first.A,first.B,second.C,second.A);
            EdgeEdge(first.B,first.C,second.A,second.B);EdgeEdge(first.B,first.C,second.B,second.C);EdgeEdge(first.B,first.C,second.C,second.A);
            EdgeEdge(first.C,first.A,second.A,second.B);EdgeEdge(first.C,first.A,second.B,second.C);EdgeEdge(first.C,first.A,second.C,second.A);
        }
    }
}
