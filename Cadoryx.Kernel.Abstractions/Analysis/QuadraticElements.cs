using Cadoryx.Db;

namespace Cadoryx.Kernel.Abstractions.Analysis;

/// <summary>Shape functions and rules of the ten-node tetrahedron on the reference element 0 ≤ r,s,t, r+s+t ≤ 1.</summary>
public static class QuadraticTetrahedron
{
    private const double A=.58541019662496845446,B=.13819660112501051518;
    /// <summary>r, s, t, weight of the four points that integrate the stiffness of a straight element exactly.</summary>
    public static readonly (double R,double S,double T,double W)[] Four=[(B,B,B,1/24.0),(A,B,B,1/24.0),(B,A,B,1/24.0),(B,B,A,1/24.0)];
    /// <summary>Eleven points, exact to degree four: volumes and loads of curved elements.</summary>
    public static readonly (double R,double S,double T,double W)[] Eleven=MakeEleven();
    private static (double,double,double,double)[] MakeEleven()
    {
        const double w1=-74/5625.0,w2=343/45000.0,w3=56/2250.0,a=11/14.0,b=1/14.0,c=.399403576166799219,d=.100596423833200785;
        return [(.25,.25,.25,w1),(b,b,b,w2),(a,b,b,w2),(b,a,b,w2),(b,b,a,w2),(c,c,d,w3),(c,d,c,w3),(d,c,c,w3),(c,d,d,w3),(d,c,d,w3),(d,d,c,w3)];
    }
    public static void Shape(double r,double s,double t,Span<double> n)
    {
        double q=1-r-s-t;
        n[0]=q*(2*q-1);n[1]=r*(2*r-1);n[2]=s*(2*s-1);n[3]=t*(2*t-1);
        n[4]=4*q*r;n[5]=4*r*s;n[6]=4*q*s;n[7]=4*q*t;n[8]=4*r*t;n[9]=4*s*t;
    }
    /// <summary>∂N/∂r, ∂N/∂s, ∂N/∂t of every node, thirty values.</summary>
    public static void Derivatives(double r,double s,double t,Span<double> d)
    {
        double q=1-r-s-t;
        void Set(Span<double> d,int i,double a,double b,double c){d[3*i]=a;d[3*i+1]=b;d[3*i+2]=c;}
        double q0=1-4*q;
        Set(d,0,q0,q0,q0);Set(d,1,4*r-1,0,0);Set(d,2,0,4*s-1,0);Set(d,3,0,0,4*t-1);
        Set(d,4,4*(q-r),-4*r,-4*r);Set(d,5,4*s,4*r,0);Set(d,6,-4*s,4*(q-s),-4*s);
        Set(d,7,-4*t,-4*t,4*(q-t));Set(d,8,4*t,0,4*r);Set(d,9,0,4*t,4*s);
    }
    /// <summary>The determinant of ∂x/∂(r,s,t); its three rows are returned.</summary>
    public static double Jacobian(ReadOnlySpan<Vector3d> nodes,ReadOnlySpan<int> element,ReadOnlySpan<double> d,out Vector3d jr,out Vector3d js,out Vector3d jt)
    {
        jr=js=jt=Vector3d.Zero;
        for(int i=0;i<10;i++){var p=nodes[element[i]];jr+=p*d[3*i];js+=p*d[3*i+1];jt+=p*d[3*i+2];}
        return jr.Dot(js.Cross(jt));
    }
    private static readonly (double R,double S,double T)[] Checks=[(0,0,0),(1,0,0),(0,1,0),(0,0,1),(.5,0,0),(.5,.5,0),(0,.5,0),(0,0,.5),(.5,0,.5),(0,.5,.5),
        (B,B,B),(A,B,B),(B,A,B),(B,B,A),(.25,.25,.25)];
    /// <summary>The smallest Jacobian at the nodes and the integration points relative to the straight element.</summary>
    public static double SmallestScaledJacobian(ReadOnlySpan<Vector3d> nodes,ReadOnlySpan<int> element)
    {
        var a=nodes[element[0]];double straight=(nodes[element[1]]-a).Dot((nodes[element[2]]-a).Cross(nodes[element[3]]-a));
        if(!(straight>0))return double.NegativeInfinity;
        Span<double> d=stackalloc double[30];double low=double.MaxValue;
        foreach(var (r,s,t) in Checks){Derivatives(r,s,t,d);low=Math.Min(low,Jacobian(nodes,element,d,out _,out _,out _)/straight);}
        return low;
    }
    public static double Volume(ReadOnlySpan<Vector3d> nodes,ReadOnlySpan<int> element)
    {
        Span<double> d=stackalloc double[30];double v=0;
        foreach(var (r,s,t,w) in Eleven){Derivatives(r,s,t,d);v+=w*Jacobian(nodes,element,d,out _,out _,out _);}
        return v;
    }
    public static void Dihedrals(Vector3d a,Vector3d b,Vector3d c,Vector3d d,ref double low,ref double high)
    {
        ReadOnlySpan<Vector3d> p=[a,b,c,d];
        for(int i=0;i<4;i++)
            for(int j=i+1;j<4;j++)
            {
                int k=0;while(k==i||k==j)k++;
                int l=6-i-j-k;var e=(p[j]-p[i]);e/=e.Length;var u=p[k]-p[i];var v=p[l]-p[i];u-=e*e.Dot(u);v-=e*e.Dot(v);
                double angle=Math.Atan2(u.Cross(v).Length,u.Dot(v))*180/Math.PI;low=Math.Min(low,angle);high=Math.Max(high,angle);
            }
    }
}

/// <summary>Shape functions and the seven-point rule of the six-node triangle.</summary>
public static class QuadraticTriangle
{
    public static readonly (double R,double S,double W)[] Seven=MakeSeven();
    private static (double,double,double)[] MakeSeven()
    {
        double q=Math.Sqrt(15);double a=(6-q)/21,b=(6+q)/21,wa=(155-q)/2400,wb=(155+q)/2400;
        return [(1/3.0,1/3.0,9/80.0),(a,a,wa),(1-2*a,a,wa),(a,1-2*a,wa),(b,b,wb),(1-2*b,b,wb),(b,1-2*b,wb)];
    }
    public static void Shape(double r,double s,Span<double> n)
    {
        double q=1-r-s;n[0]=q*(2*q-1);n[1]=r*(2*r-1);n[2]=s*(2*s-1);n[3]=4*q*r;n[4]=4*r*s;n[5]=4*q*s;
    }
    /// <summary>The outward normal times the area element.</summary>
    public static Vector3d Normal(ReadOnlySpan<Vector3d> nodes,ReadOnlySpan<int> t,double r,double s)
    {
        double q=1-r-s;Span<double> dr=[1-4*q,4*r-1,0,4*(q-r),4*s,-4*s],ds=[1-4*q,0,4*s-1,-4*r,4*r,4*(q-s)];
        var u=Vector3d.Zero;var v=Vector3d.Zero;
        for(int i=0;i<6;i++){u+=nodes[t[i]]*dr[i];v+=nodes[t[i]]*ds[i];}
        return u.Cross(v);
    }
    public static double Area(ReadOnlySpan<Vector3d> nodes,ReadOnlySpan<int> t)
    {
        double a=0;foreach(var (r,s,w) in Seven)a+=w*Normal(nodes,t,r,s).Length;
        return a;
    }
}
