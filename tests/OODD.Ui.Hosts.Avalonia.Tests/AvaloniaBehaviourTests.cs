// (g) Avalonia 这一腿特有的断言。
//
// 这一组是这条腿最容易翻车的地方，三条各有各的坑：
//
//   1. 缩放只发生一次。Avalonia 已经把 RenderScaling 乘进画布矩阵了
//      （11.3.18 实测：DrawingContextImpl 的 _postTransform = CreateScale(dpi/96)，
//      ServerVisualRenderContext 又把视觉的全局矩阵写进 Canvas.Transform），
//      所以宿主必须声明"画布已经预乘过缩放"，内核才不会再乘一次。
//      症状：200% 下整个网格大了一倍，而且只画出一半。
//
//   2. 命中测试不能恒 false。11.3.18 里 CompositionRenderData.HitTest
//      逐条问绘制操作，全 false 就整块跳过——画面照常显示，
//      但 PointerPressed/Moved/Released/Wheel 一个都收不到（"点不动任何东西"）。
//
//   3. 内核渲染只在 UI 线程。ICustomDrawOperation.Render 发生在**渲染线程**，
//      而内核渲染会清空并重建命中表——在渲染线程上直接对内核开画就是数据竞争。
//      所以内容在 UI 线程录成 SKPicture，渲染线程只重放。

using System;
using System.Reflection;
using System.Threading;
using Avalonia;
using Avalonia.Rendering.SceneGraph;
using SkiaSharp;
using OODD.PropertyGrid;
using OODD.PropertyGrid.Samples;
using OODD.Ui.Hosting;
using Xunit;

namespace OODD.Ui.Hosts.Avalonia.Tests
{
    public sealed class AvaloniaBehaviourTests
    {
        // ------------------------------------------------------------ 缩放只发生一次

        /// <summary>
        /// 宿主必须声明"画布已经把缩放预乘进 CTM"。
        /// </summary>
        /// <remarks>
        /// 基座里那一条是 protected virtual（<c>UiHostBase.CanvasPreScaled</c>），
        /// C# 不允许在重写时放宽访问修饰符，所以这里用反射直接读**基座那一个成员**
        /// 的值——读到的就是内核渲染时真正会用到的那一份，不是另一个影子。
        /// </remarks>
        [Fact]
        public void 宿主声明画布已经预乘过缩放()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());

            PropertyInfo? property = typeof(UiHostBase).GetProperty(
                "CanvasPreScaled",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

            Assert.NotNull(property);
            object? value = property.GetValue(harness.Host);
            Assert.True(value is bool flag && flag, "内核读到的 CanvasPreScaled 不是 true");
            Assert.True(harness.Host.CanvasIsPreScaled);
        }

        /// <summary>
        /// 同一份网格，scale=1 与 scale=2 各画一帧：**墨点数必须一样**，
        /// 而画布尺寸差 2 倍。
        /// </summary>
        /// <remarks>
        /// 原理：内核按 ScaleFactor 把逻辑尺寸算成"设备像素 / scale"，
        /// 两次的逻辑尺寸相同 → 布局相同 → 内容相同；
        /// 又因为宿主声明了"画布已经预乘过缩放"，内核不会再乘一次 scale，
        /// 于是两次画出来的像素完全一样（第二张只是更大一圈的空白）。
        /// <para>
        /// 如果内核多乘了一次 scale，第二帧的内容会被放大两倍，墨点数随之暴涨，
        /// 这条断言立刻塌。
        /// </para>
        /// </remarks>
        [Fact]
        public void 缩放只发生一次_两个倍率下墨点数相同()
        {
            int inkAtOne;
            int inkAtTwo;
            int widthAtOne;
            int widthAtTwo;

            using (AvaloniaHarness one = new AvaloniaHarness(new DeviceModel()))
            {
                one.Render(1f);
                inkAtOne = one.Ink();
                widthAtOne = one.Width;
            }

            using (AvaloniaHarness two = new AvaloniaHarness(
                       new DeviceModel(),
                       AvaloniaHarness.SurfaceWidth * 2,
                       AvaloniaHarness.SurfaceHeight * 2))
            {
                two.Render(2f);
                inkAtTwo = two.Ink();
                widthAtTwo = two.Width;
            }

            Assert.Equal(AvaloniaHarness.SurfaceWidth * 2, widthAtTwo);
            Assert.True(widthAtTwo > widthAtOne, "第二块画布没有变大");

            Assert.True(inkAtOne > 0, "第一帧没有墨，这条断言等于没测");

            // 2026-11 起文本编辑器常态有一圈 1px 圆角边框（"这里能编辑"的常驻视觉）。
            // 这圈框在两个倍率下有亚像素舍入差（实测 16/113626 ≈ 0.014%），
            // 断言放宽到 0.1% 容差：真被二次放大的墨点会暴涨数倍，这个窗子拦得住塌方、放得过舍入。
            double inkRatio = (double)Math.Abs(inkAtTwo - inkAtOne) / inkAtOne;
            Assert.True(inkRatio <= 0.001, $"墨点数差超容差: scale1={inkAtOne} scale2={inkAtTwo}");
        }

        /// <summary>
        /// 同一份网格，两个倍率下的**布局**也必须一样：
        /// scale=2 时内核算出的逻辑尺寸仍然是 420×600（设备像素 ÷ scale）。
        /// </summary>
        [Fact]
        public void 两个倍率下的逻辑布局相同()
        {
            using AvaloniaHarness one = new AvaloniaHarness(new DeviceModel());
            one.Render(1f);
            SKRect boundsAtOne = one.Grid.Bounds;

            using AvaloniaHarness two = new AvaloniaHarness(
                new DeviceModel(),
                AvaloniaHarness.SurfaceWidth * 2,
                AvaloniaHarness.SurfaceHeight * 2);
            two.Render(2f);
            SKRect boundsAtTwo = two.Grid.Bounds;

            Assert.Equal(boundsAtOne.Width, boundsAtTwo.Width, 2);
            Assert.Equal(boundsAtOne.Height, boundsAtTwo.Height, 2);
        }

        // ------------------------------------------------------------ 命中测试

        /// <summary>
        /// 假绘制操作的命中测试不能恒 false：画面里的点必须命中，画面外的点必须不命中。
        /// </summary>
        [Fact]
        public void 绘制操作的命中测试不是恒false()
        {
            SKPicture picture = RecordBlankPicture();
            var operation = new AvaloniaGridDrawOperation(new Rect(0, 0, 200, 100), picture);

            var asInterface = (ICustomDrawOperation)operation;

            Assert.True(asInterface.HitTest(new Point(10, 10)), "画面内的点居然不命中");
            Assert.True(asInterface.HitTest(new Point(199, 99)), "画面内的点居然不命中");
            Assert.False(asInterface.HitTest(new Point(500, 500)), "画面外的点居然命中");
            Assert.False(asInterface.HitTest(new Point(-5, -5)), "画面外的点居然命中");
        }

        /// <summary>
        /// 假绘制操作在没有内容时也不能恒 true 到把整屏都吃掉：
        /// 边界之外的点必须不命中。
        /// </summary>
        [Fact]
        public void 绘制操作的命中范围就是绘制区()
        {
            SKPicture picture = RecordBlankPicture();
            var operation = new AvaloniaGridDrawOperation(new Rect(10, 20, 200, 100), picture);

            Assert.True(operation.HitTest(new Point(15, 25)));
            Assert.False(operation.HitTest(new Point(5, 25)));
            Assert.False(operation.HitTest(new Point(15, 15)));
        }

        // ------------------------------------------------------------ 线程纪律

        /// <summary>
        /// 内核渲染只允许在 UI 线程：别的线程调进来必须被拒。
        /// </summary>
        /// <remarks>
        /// 症状不是"偶尔画歪"那么轻：内核渲染会清空并重建命中表，
        /// 渲染线程一边重建、一边 UI 线程在读同一批表，就是数据竞争。
        /// 所以这里做成硬约束：不在 UI 线程就抛，而不是让它悄悄跑出一个偶发错位的画面。
        /// </remarks>
        [Fact]
        public void 非UI线程调内核渲染会被拒()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            harness.Render();

            int uiThread = harness.Host.UiThreadId;
            Assert.Equal(uiThread, harness.Host.LastRenderThreadId);

            Exception? captured = null;
            var worker = new Thread(() =>
            {
                try
                {
                    using var surface = SKSurface.Create(new SKImageInfo(
                        AvaloniaHarness.SurfaceWidth,
                        AvaloniaHarness.SurfaceHeight,
                        SKColorType.Bgra8888,
                        SKAlphaType.Premul));
                    harness.Host.RenderTo(surface.Canvas, AvaloniaHarness.SurfaceWidth, AvaloniaHarness.SurfaceHeight, 1f);
                }
                catch (Exception ex)
                {
                    captured = ex;
                }
            });

            worker.Start();
            worker.Join();

            Assert.IsType<InvalidOperationException>(captured);
            Assert.Equal(uiThread, harness.Host.LastRenderThreadId);
        }

        /// <summary>
        /// 渲染线程那条路（重放录好的画面）与内核渲染那条路（UI 线程）**不是同一条线程**，
        /// 而且渲染线程那条路上没有内核引用——它想碰内核也碰不到。
        /// </summary>
        /// <remarks>
        /// 结论：内核的渲染不在渲染线程上发生。
        /// </remarks>
        [Fact]
        public void 渲染线程那条路与内核渲染不是同一条线程()
        {
            using AvaloniaHarness harness = new AvaloniaHarness(new DeviceModel());
            harness.Render();

            int uiThread = harness.Host.UiThreadId;
            int replayThread = 0;

            SKPicture picture = RecordBlankPicture();
            var operation = new AvaloniaGridDrawOperation(new Rect(0, 0, 200, 100), picture);

            var worker = new Thread(() =>
            {
                operation.Render(null!);
                replayThread = operation.LastReplayThreadId;
            });

            worker.Start();
            worker.Join();

            Assert.NotEqual(uiThread, replayThread);
            Assert.Equal(uiThread, harness.Host.LastRenderThreadId);

            // 渲染线程那条路上不能有内核引用：它一旦能拿到网格就能重建命中表。
            foreach (FieldInfo field in typeof(AvaloniaGridDrawOperation).GetFields(
                         BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            {
                Assert.False(typeof(AvaloniaPropertyGridHost).IsAssignableFrom(field.FieldType),
                    "绘制操作上出现了宿主引用：" + field.Name);
                Assert.False(typeof(PropertyGridWidget).IsAssignableFrom(field.FieldType),
                    "绘制操作上出现了网格引用：" + field.Name);
            }
        }

        // ------------------------------------------------------------ 坐标换算

        /// <summary>指针坐标（DIP）→ 内核逻辑坐标是恒等：不再除一次 scale。</summary>
        [Fact]
        public void 指针坐标到逻辑坐标是恒等()
        {
            Assert.Equal(37.5, AvaloniaHostGeometry.ToLogicalX(37.5), 6);
            Assert.Equal(37.5, AvaloniaHostGeometry.ToLogicalY(37.5), 6);
            Assert.Equal(-12.0, AvaloniaHostGeometry.ToLogicalX(-12.0), 6);
        }

        /// <summary>设备像素 → 逻辑坐标除一次 scale；逻辑 → 设备乘一次 scale。</summary>
        [Fact]
        public void 设备坐标与逻辑坐标之间只换算一次()
        {
            Assert.Equal(37.0, AvaloniaHostGeometry.ToLogicalX(74.0, 2.0), 6);
            Assert.Equal(37.0, AvaloniaHostGeometry.ToLogicalY(74.0, 2.0), 6);
            Assert.Equal(74.0, AvaloniaHostGeometry.ToDeviceX(37.0, 2.0), 6);
            Assert.Equal(74.0, AvaloniaHostGeometry.ToDeviceY(37.0, 2.0), 6);
        }

        /// <summary>缩放系数非正数时按 1 处理：除零会让候选窗飞到无穷远。</summary>
        [Fact]
        public void 缩放系数非正数时按1处理()
        {
            Assert.Equal(10.0, AvaloniaHostGeometry.ToLogicalX(10.0, 0.0), 6);
            Assert.Equal(10.0, AvaloniaHostGeometry.ToDeviceX(10.0, -1.0), 6);
        }

        // ------------------------------------------------------------ 工具

        /// <summary>录一张空白画面。</summary>
        /// <returns>录好的画面。</returns>
        private static SKPicture RecordBlankPicture()
        {
            var recorder = new SKPictureRecorder();
            using (SKCanvas? canvas = recorder.BeginRecording(new SKRect(0, 0, 200, 100)))
            {
                canvas?.Clear(SKColors.White);
            }

            return recorder.EndRecording();
        }
    }
}
