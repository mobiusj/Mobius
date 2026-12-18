namespace Mobius;

public partial class Shell
{
    static readonly Lazy<DrawingImage> homeSilk = new(() => SilkFrame(0));
    // Reload replaces the view. Keep only its last presented frame and matching time.
    (double Time, DrawingImage? Frame) silkPosition;
    Action? releaseSilk;
    bool drawingSilk;
    bool StaticSilk => prefs.ReduceMotion || !SystemParameters.ClientAreaAnimation;

    Image WorkspaceSilk()
    {
        releaseSilk?.Invoke();
        var art = new Image { Source = StaticSilk ? homeSilk.Value : silkPosition.Frame ?? homeSilk.Value,
            Height = 151, IsHitTestVisible = false };
        var clock = new Stopwatch();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(42) };
        double startAt = 0;
        int generation = 0;
        bool released = false;
        timer.Tick += async (_,_) => {
            if (drawingSilk || !clock.IsRunning) return;
            drawingSilk = true;
            try
            {
                int current = generation;
                var seconds = startAt + clock.Elapsed.TotalSeconds;
                var frame = await Task.Run(() => SilkFrame(seconds));
                if (current != generation || !clock.IsRunning || StaticSilk) return;
                art.Source = frame;
                silkPosition = (seconds,frame);
            }
            finally { drawingSilk = false; }
        };
        void Stop()
        {
            generation++;
            timer.Stop();
            clock.Stop();
        }
        void Refresh(object? sender, EventArgs args)
        {
            if (released) return;
            if (!art.IsLoaded || !art.IsVisible || WindowState == WindowState.Minimized || StaticSilk)
            {
                Stop();
                if (StaticSilk) art.Source = homeSilk.Value;
                return;
            }
            if (clock.IsRunning) return;
            art.Source = silkPosition.Frame ?? homeSilk.Value;
            startAt = silkPosition.Time;
            clock.Restart();
            timer.Start();
        }
        art.IsVisibleChanged += (_,_) => Refresh(null,EventArgs.Empty);
        art.Loaded += (_,_) => {
            if (released) return;
            StateChanged += Refresh;
            SystemParameters.StaticPropertyChanged += Refresh;
            Refresh(null,EventArgs.Empty);
        };
        void Release()
        {
            if (released) return;
            released = true;
            Stop();
            StateChanged -= Refresh;
            SystemParameters.StaticPropertyChanged -= Refresh;
            releaseSilk = null;
        }
        releaseSilk = Release;
        art.Unloaded += (_,_) => Release();
        return art;
    }

    static DrawingImage SilkFrame(double seconds)
    {
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            void Light(double x, double y, double width, double height, string color)
            {
                var tint = (Color)ColorConverter.ConvertFromString(color);
                dc.DrawEllipse(new RadialGradientBrush(tint, tint with { A = 0 }), null, new Point(x,y), width,height);
            }
            Light(88,80,85,78,"#47EE82AF");
            Light(158,76,83,79,"#4D4C98FF");
            Light(124,132,83,28,"#267843DF");
            Light(117,79,63,65,"#71ECF8FF");
            Light(140,46,44,43,"#6A38ADF8");
            Light(92,67,42,32,"#49E876AE");
            // Each pair of cubic contours defines the opposing edges of a translucent strip.
            int layer = 0;
            void Ribbon(string rose, string violet, string blue, Point[] a, Point[] b)
            {
                int index = layer++;
                double phase = seconds * (.22 + index * .061);
                double roll = phase * (index == 2 ? -.48 : .56);
                double pitch = .26 * Math.Sin(phase * 1.4);
                double yaw = .35 * Math.Sin(phase * (index % 2 == 0 ? 1 : -1));
                // Lift the original cubic control net into depth. The two edges of each
                // strip have different depths, so turning it reveals the opposite fold.
                void Project(Point[] edge, double side)
                {
                    for (int j = 0; j < edge.Length; j++)
                    {
                        double theta = Math.Tau * j / (edge.Length-1) + index * 1.3;
                        double z = 25 * Math.Sin(theta * 2 + side) + side * 12;
                        double x = edge[j].X - 121;
                        double y = edge[j].Y - 80 + 4 * Math.Cos(theta) * Math.Sin(phase * 2.2);
                        (x,z) = (x*Math.Cos(yaw) + z*Math.Sin(yaw), z*Math.Cos(yaw) - x*Math.Sin(yaw));
                        y = y*Math.Cos(pitch) - z*Math.Sin(pitch);
                        edge[j] = new(121 + x*Math.Cos(roll) - y*Math.Sin(roll), 80 + x*Math.Sin(roll) + y*Math.Cos(roll));
                    }
                }
                if (seconds > 0) { Project(a, -1); Project(b, 1); }
                var ink = new LinearGradientBrush { StartPoint = new Point(0,.3), EndPoint = new Point(1,.6) };
                ink.GradientStops.Add(new((Color)ColorConverter.ConvertFromString(rose), 0));
                ink.GradientStops.Add(new((Color)ColorConverter.ConvertFromString(violet), .47));
                ink.GradientStops.Add(new((Color)ColorConverter.ConvertFromString(blue), 1));
                ink.Freeze();
                var thin = new Pen(ink,.59);
                var seam = new Pen(ink,.73);
                for (int i = 0; i <= 52; i++)
                {
                    double t = .5 - .5 * Math.Cos(i*Math.PI/52);
                    Point At(int j) => a[j] + (b[j] - a[j])*t;
                    var shape = new StreamGeometry();
                    using (var path = shape.Open())
                    {
                        path.BeginFigure(At(0),false,true);
                        for (int j = 1; j < a.Length; j += 3) path.BezierTo(At(j),At(j+1),At(j+2),true,true);
                    }
                    dc.PushOpacity(i % 13 == 0 ? .46 : .19);
                    dc.DrawGeometry(null,i % 13 == 0 ? seam : thin,shape);
                    dc.Pop();
                }
            }
            Ribbon("#E06899","#7559DE","#1E8BEA",
                [new(54,82),new(51,44),new(92,9),new(126,11),new(160,13),new(197,56),new(188,91),
                 new(179,126),new(144,158),new(107,147),new(70,136),new(57,120),new(54,82)],
                [new(74,67),new(71,49),new(102,68),new(114,35),new(126,2),new(163,49),new(169,84),
                 new(175,119),new(137,79),new(120,122),new(103,165),new(77,85),new(74,67)]);
            Ribbon("#E480A1","#9D78F5","#29AFFA",
                [new(59,99),new(51,77),new(84,53),new(101,27),new(118,1),new(164,22),new(182,64),
                 new(200,106),new(141,44),new(106,98),new(71,152),new(67,121),new(59,99)],
                [new(60,91),new(65,59),new(97,96),new(110,63),new(123,30),new(159,36),new(165,57),
                 new(171,78),new(145,99),new(111,102),new(77,105),new(55,123),new(60,91)]);
            Ribbon("#B757A1","#493EC4","#1168BC",
                [new(73,50),new(95,15),new(148,74),new(169,49),new(190,24),new(194,99),new(170,112),
                 new(146,125),new(138,162),new(103,140),new(68,118),new(51,85),new(73,50)],
                [new(69,83),new(68,29),new(96,100),new(123,69),new(150,38),new(174,81),new(149,84),
                 new(124,87),new(163,131),new(134,135),new(105,139),new(70,137),new(69,83)]);
            Ribbon("#D73D7A","#6C51C9","#3AAAEA",
                [new(81,55),new(93,42),new(120,65),new(148,44),new(176,23),new(199,96),new(172,89),
                 new(145,82),new(137,142),new(116,109),new(95,76),new(69,68),new(81,55)],
                [new(70,78),new(49,27),new(115,58),new(136,75),new(157,92),new(190,47),new(169,99),
                 new(148,151),new(137,101),new(116,99),new(95,97),new(91,129),new(70,78)]);
        }
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}
