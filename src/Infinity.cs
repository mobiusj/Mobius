using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;

namespace Mobius;

public partial class Shell
{
    static readonly GeometryModel3D ribbon = BuildRibbon();

    static GeometryModel3D BuildRibbon()
    {
        const int slices = 144, sides = 12;
        var mesh = new MeshGeometry3D();
        for (int i = 0; i <= slices; i++)
        {
            double t = Math.Tau * i / slices;
            var center = new Point3D(1.8*Math.Sin(t),.77*Math.Sin(2*t),.46*Math.Cos(t));
            var tangent = new Vector3D(1.8*Math.Cos(t),1.54*Math.Cos(2*t),-.46*Math.Sin(t));
            tangent.Normalize();
            var normal = Vector3D.CrossProduct(tangent,new Vector3D(0,0,1));
            normal.Normalize();
            var binormal = Vector3D.CrossProduct(normal,tangent);
            var twist = t/2 + .38*Math.Sin(2*t);
            var width = normal*Math.Cos(twist) + binormal*Math.Sin(twist);
            var depth = binormal*Math.Cos(twist) - normal*Math.Sin(twist);
            for (int j = 0; j < sides; j++)
            {
                double a = Math.Tau*j/sides;
                var point = center + width*(.30*Math.Cos(a)) + depth*(.13*Math.Sin(a));
                mesh.Positions.Add(point);
                var n = width*(Math.Cos(a)/.30) + depth*(Math.Sin(a)/.13);
                n.Normalize();
                mesh.Normals.Add(n);
                mesh.TextureCoordinates.Add(new Point(.5+point.X/4.3,.5-point.Y/2.3));
                if (i == 0) continue;
                int b = i*sides+j, c = i*sides+(j+1)%sides;
                foreach (var index in new[] { b-sides,b,c,c,c-sides,b-sides }) mesh.TriangleIndices.Add(index);
            }
        }
        var gradient = new LinearGradientBrush(Color.FromRgb(133,67,223), Color.FromRgb(49,156,249),12);
        gradient.GradientStops.Add(new GradientStop(Color.FromRgb(35,115,248),.52));
        var material = new MaterialGroup();
        material.Children.Add(new DiffuseMaterial(gradient));
        material.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromRgb(165,210,255)),40));
        var model = new GeometryModel3D(mesh,material) { BackMaterial = material };
        model.Freeze();
        return model;
    }

    internal Viewport3D Infinity(double width,bool once = false)
    {
        var view = new Viewport3D { Width = width, Height = width*.6, VerticalAlignment = VerticalAlignment.Center,
            Camera = new OrthographicCamera(new Point3D(0,0,7),new Vector3D(0,0,-1),new Vector3D(0,1,0),4.45) };
        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Color.FromRgb(100,110,145)));
        scene.Children.Add(new DirectionalLight(Colors.White,new Vector3D(-.45,-1,-.8)));
        scene.Children.Add(new DirectionalLight(Color.FromRgb(115,153,225),new Vector3D(1,.7,-.3)));
        var tilt = new AxisAngleRotation3D(new Vector3D(1,.38,0),-8);
        scene.Children.Add(new Model3DGroup { Children = { ribbon }, Transform = new RotateTransform3D(tilt) });
        view.Children.Add(new ModelVisual3D { Content = scene });
        void Animate()
        {
            tilt.BeginAnimation(AxisAngleRotation3D.AngleProperty,null);
            if (!view.IsVisible || prefs.ReduceMotion || !SystemParameters.ClientAreaAnimation) return;
            var motion = new DoubleAnimation(once ? -8 : -14,once ? 352 : 20,TimeSpan.FromSeconds(once ? 1 : 2.6)) {
                AutoReverse = !once, RepeatBehavior = once ? new RepeatBehavior(1) : RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            Timeline.SetDesiredFrameRate(motion,30);
            tilt.BeginAnimation(AxisAngleRotation3D.AngleProperty,motion);
        }
        view.IsVisibleChanged += (_,_) => Animate();
        return view;
    }

    Grid FlowLines(bool incoming)
    {
        var layer = new Grid { IsHitTestVisible = false, ClipToBounds = true, Height = 100 };
        layer.SizeChanged += (_,_) => {
            layer.Children.Clear();
            var width = layer.ActualWidth;
            if (width < 2) return;
            for (int band = -1; band <= 1; band++)
            {
                double from = 50 + band*(incoming ? 28 : 8);
                double to = 50 + band*(incoming ? 8 : 28);
                var path = new PathFigure { StartPoint = new Point(0,from) };
                path.Segments.Add(new BezierSegment(new Point(width*.52,from),new Point(width*.48,to),new Point(width,to),true));
                var geometry = new PathGeometry(new[] { path });
                for (int j=-2; j<=2; j++)
                {
                    var line = new System.Windows.Shapes.Path { Data = geometry, StrokeThickness = .8, Opacity = .28, RenderTransform = new TranslateTransform(0,j*2.3) };
                    line.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,incoming ? "Muted" : "Blue");
                    layer.Children.Add(line);
                }
                if (prefs.ReduceMotion || !SystemParameters.ClientAreaAnimation) continue;
                var move = new TranslateTransform();
                var dot = new System.Windows.Shapes.Ellipse { Width = 5, Height = 5, HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0,-2,0,0),RenderTransform = move };
                dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,incoming ? "Muted" : "Blue");
                layer.Children.Add(dot);
                foreach (var axis in new[] { PathAnimationSource.X,PathAnimationSource.Y })
                {
                    var motion = new DoubleAnimationUsingPath { PathGeometry = geometry, Source = axis, Duration = TimeSpan.FromSeconds(1.9),
                        BeginTime = TimeSpan.FromSeconds((band+1)*.36), RepeatBehavior = RepeatBehavior.Forever };
                    Timeline.SetDesiredFrameRate(motion,30);
                    move.BeginAnimation(axis == PathAnimationSource.X ? TranslateTransform.XProperty : TranslateTransform.YProperty,motion);
                }
            }
        };
        layer.Unloaded += (_,_) => layer.Children.Clear();
        return layer;
    }
}
