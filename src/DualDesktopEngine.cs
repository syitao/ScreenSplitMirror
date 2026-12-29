using System;
using System.Diagnostics;
using System.Threading;
using SharpDX;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using Device = SharpDX.Direct3D11.Device;
using Resource = SharpDX.DXGI.Resource;
using Result = SharpDX.Result;

namespace ScreenSplitMirror
{
    /// <summary>
    /// Captures two virtual Windows desktops with Desktop Duplication and renders
    /// them side by side into one full-screen swap chain on the physical monitor.
    /// </summary>
    internal sealed class DualDesktopEngine : IDisposable
    {
        private readonly IntPtr viewerHwnd;
        private readonly string leftDeviceName;
        private readonly string rightDeviceName;
        private readonly int viewerWidth;
        private readonly int viewerHeight;
        private readonly int leftWidth;
        private readonly int rightWidth;

        private readonly object sync = new object();
        private Thread worker;
        private volatile bool stopRequested;
        private bool disposed;
        private bool running;
        private string lastError;
        private string gpuName;
        private double currentFps;
        private long totalFrames;

        private const int DxgiErrorWaitTimeout = unchecked((int)0x887A0027);
        private const int DxgiErrorAccessLost = unchecked((int)0x887A0026);
        private const int DxgiErrorSessionDisconnected = unchecked((int)0x887A0028);

        public DualDesktopEngine(
            IntPtr viewerHwnd,
            string leftDeviceName,
            string rightDeviceName,
            int viewerWidth,
            int viewerHeight,
            int leftWidth,
            int rightWidth)
        {
            if (viewerHwnd == IntPtr.Zero) throw new ArgumentException("Viewer window handle is not valid.");
            if (viewerWidth != leftWidth + rightWidth || viewerWidth <= 0 || viewerHeight <= 0)
                throw new ArgumentException("Invalid viewer geometry.");
            this.viewerHwnd = viewerHwnd;
            this.leftDeviceName = leftDeviceName;
            this.rightDeviceName = rightDeviceName;
            this.viewerWidth = viewerWidth;
            this.viewerHeight = viewerHeight;
            this.leftWidth = leftWidth;
            this.rightWidth = rightWidth;
        }

        public bool IsRunning { get { lock (sync) { return running; } } }
        public string LastError { get { lock (sync) { return lastError; } } }
        public string GpuName { get { lock (sync) { return gpuName; } } }
        public double CurrentFps { get { lock (sync) { return currentFps; } } }
        public long TotalFrames { get { lock (sync) { return totalFrames; } } }

        public void Start()
        {
            lock (sync)
            {
                if (disposed) throw new ObjectDisposedException("DualDesktopEngine");
                if (running) return;
                lastError = null;
                gpuName = null;
                currentFps = 0.0;
                totalFrames = 0;
                stopRequested = false;
                running = true;
                worker = new Thread(RenderLoop);
                worker.IsBackground = true;
                worker.Name = "ScreenSplitMirror Dual Desktop";
                worker.Start();
            }
        }

        public void Stop()
        {
            Thread threadToJoin;
            lock (sync)
            {
                stopRequested = true;
                threadToJoin = worker;
                worker = null;
            }
            if (threadToJoin != null && threadToJoin.IsAlive &&
                threadToJoin.ManagedThreadId != Thread.CurrentThread.ManagedThreadId)
            {
                threadToJoin.Join(4000);
            }
            lock (sync) { running = false; }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Stop();
        }

        private void RenderLoop()
        {
            Device device = null;
            OutputDuplication leftDup = null;
            OutputDuplication rightDup = null;
            SwapChain1 viewerSwap = null;
            Texture2D leftLatest = null;
            Texture2D rightLatest = null;

            try
            {
                string selectedGpu;
                OpenDuplications(out device, out leftDup, out rightDup, out selectedGpu);
                lock (sync) { gpuName = selectedGpu; }

                using (Factory2 factory2 = new Factory2())
                {
                    viewerSwap = CreateSwapChain(factory2, device, viewerHwnd, viewerWidth, viewerHeight);
                }

                leftLatest = CreateLatestTexture(device, leftWidth, viewerHeight);
                rightLatest = CreateLatestTexture(device, rightWidth, viewerHeight);
                DeviceContext context = device.ImmediateContext;

                bool leftReady = false;
                bool rightReady = false;
                Stopwatch fpsWatch = Stopwatch.StartNew();
                long ticksPerFrame = Math.Max(1L, Stopwatch.Frequency / 60L);
                long nextPresentAt = Stopwatch.GetTimestamp();
                long frames = 0;
                long fpsBase = 0;

                while (!stopRequested)
                {
                    bool leftNew = CaptureOne(leftDup, leftLatest, context, 0);
                    bool rightNew = CaptureOne(rightDup, rightLatest, context, 0);
                    if (leftNew) leftReady = true;
                    if (rightNew) rightReady = true;

                    // Desktop Duplication is change-driven, but the viewer must keep
                    // presenting its flip-model swap chain even when both desktops are
                    // static. Otherwise the displayed frame rate collapses whenever
                    // neither desktop is producing new pixels.
                    long now = Stopwatch.GetTimestamp();
                    if (leftReady && rightReady && now >= nextPresentAt)
                    {
                        using (Texture2D backBuffer = viewerSwap.GetBackBuffer<Texture2D>(0))
                        {
                            context.CopySubresourceRegion(leftLatest, 0, null, backBuffer, 0, 0, 0, 0);
                            context.CopySubresourceRegion(rightLatest, 0, null, backBuffer, 0, leftWidth, 0, 0);
                        }

                        Result present = viewerSwap.Present(0, PresentFlags.None);
                        if (present.Failure) present.CheckError();
                        frames++;
                        lock (sync) { totalFrames = frames; }
                        nextPresentAt += ticksPerFrame;
                        if (nextPresentAt < now) nextPresentAt = now + ticksPerFrame;
                    }

                    double elapsed = fpsWatch.Elapsed.TotalSeconds;
                    if (elapsed >= 1.0)
                    {
                        double fps = (frames - fpsBase) / elapsed;
                        lock (sync) { currentFps = fps; }
                        fpsBase = frames;
                        fpsWatch.Restart();
                    }

                    Thread.Sleep(1);
                }
            }
            catch (Exception ex)
            {
                lock (sync) { lastError = DescribeError(ex); }
            }
            finally
            {
                SafeDispose(rightLatest);
                SafeDispose(leftLatest);
                SafeDispose(viewerSwap);
                SafeDispose(rightDup);
                SafeDispose(leftDup);
                SafeDispose(device);
                lock (sync) { running = false; }
            }
        }

        private static string DescribeError(Exception ex)
        {
            SharpDXException sdx = ex as SharpDXException;
            if (sdx != null) return sdx.Message + " (" + sdx.ResultCode + ")";
            return ex.Message;
        }

        private static bool CaptureOne(
            OutputDuplication duplication,
            Texture2D latest,
            DeviceContext context,
            int timeoutMs)
        {
            OutputDuplicateFrameInformation frameInfo;
            Resource desktopResource = null;
            Result acquire = duplication.TryAcquireNextFrame(timeoutMs, out frameInfo, out desktopResource);

            if (acquire.Success && desktopResource != null)
            {
                try
                {
                    using (Texture2D desktopTexture = desktopResource.QueryInterface<Texture2D>())
                    {
                        Texture2DDescription sourceDesc = desktopTexture.Description;
                        Texture2DDescription targetDesc = latest.Description;
                        if (sourceDesc.Width != targetDesc.Width || sourceDesc.Height != targetDesc.Height)
                        {
                            throw new InvalidOperationException(Localization.Format(
                                "虚拟桌面的实际尺寸与显示设置不一致（{0}×{1} → {2}×{3}）。",
                                "The actual virtual desktop size does not match the display settings ({0}×{1} → {2}×{3}).",
                                targetDesc.Width, targetDesc.Height, sourceDesc.Width, sourceDesc.Height));
                        }
                        context.CopySubresourceRegion(desktopTexture, 0, null, latest, 0, 0, 0, 0);
                    }
                    return true;
                }
                finally
                {
                    try { duplication.ReleaseFrame(); } catch { }
                }
            }

            if (!acquire.Success && acquire.Code != DxgiErrorWaitTimeout)
            {
                if (acquire.Code == DxgiErrorAccessLost || acquire.Code == DxgiErrorSessionDisconnected)
                {
                    throw new InvalidOperationException(Localization.T(
                        "虚拟桌面捕获已中断（显示配置或会话发生变化）。请点击顶部“停止”，再重新启动双桌面。",
                        "Virtual desktop capture was interrupted because the display configuration or session changed. Click Stop, then start dual desktop again."));
                }
                acquire.CheckError();
            }
            return false;
        }

        private void OpenDuplications(
            out Device device,
            out OutputDuplication leftDup,
            out OutputDuplication rightDup,
            out string selectedGpu)
        {
            device = null;
            leftDup = null;
            rightDup = null;
            selectedGpu = null;

            using (Factory1 factory = new Factory1())
            {
                Adapter1 selectedAdapter = null;
                Output foundLeft = null;
                Output foundRight = null;
                int adapterCount = factory.GetAdapterCount1();

                for (int ai = 0; ai < adapterCount && selectedAdapter == null; ai++)
                {
                    Adapter1 adapter = null;
                    try
                    {
                        adapter = factory.GetAdapter1(ai);
                        int outputCount = adapter.GetOutputCount();
                        for (int oi = 0; oi < outputCount; oi++)
                        {
                            Output output = adapter.GetOutput(oi);
                            OutputDescription desc = output.Description;
                            if (desc.IsAttachedToDesktop &&
                                string.Equals(desc.DeviceName, leftDeviceName, StringComparison.OrdinalIgnoreCase))
                            {
                                if (foundLeft != null) foundLeft.Dispose();
                                foundLeft = output;
                            }
                            else if (desc.IsAttachedToDesktop &&
                                     string.Equals(desc.DeviceName, rightDeviceName, StringComparison.OrdinalIgnoreCase))
                            {
                                if (foundRight != null) foundRight.Dispose();
                                foundRight = output;
                            }
                            else
                            {
                                output.Dispose();
                            }
                        }

                        if (foundLeft != null && foundRight != null)
                        {
                            selectedAdapter = adapter;
                            break;
                        }
                    }
                    catch (SharpDXException)
                    {
                    }

                    if (foundLeft != null) { foundLeft.Dispose(); foundLeft = null; }
                    if (foundRight != null) { foundRight.Dispose(); foundRight = null; }
                    SafeDispose(adapter);
                }

                if (selectedAdapter == null || foundLeft == null || foundRight == null)
                {
                    throw new InvalidOperationException(Localization.Format(
                        "未找到两块活动的虚拟桌面输出（{0} / {1}）。",
                        "Two active virtual desktop outputs were not found ({0} / {1}).",
                        leftDeviceName, rightDeviceName));
                }

                try
                {
                    device = new Device(selectedAdapter, DeviceCreationFlags.BgraSupport);
                    using (Output1 o1 = foundLeft.QueryInterface<Output1>())
                    {
                        leftDup = o1.DuplicateOutput(device);
                    }
                    using (Output1 o2 = foundRight.QueryInterface<Output1>())
                    {
                        rightDup = o2.DuplicateOutput(device);
                    }
                    selectedGpu = selectedAdapter.Description1.Description.Trim();
                }
                catch
                {
                    SafeDispose(rightDup);
                    SafeDispose(leftDup);
                    SafeDispose(device);
                    throw;
                }
                finally
                {
                    SafeDispose(foundLeft);
                    SafeDispose(foundRight);
                    SafeDispose(selectedAdapter);
                }
            }
        }

        private static SwapChain1 CreateSwapChain(
            Factory2 factory,
            Device device,
            IntPtr hwnd,
            int width,
            int height)
        {
            SwapChainDescription1 desc = new SwapChainDescription1();
            desc.Width = width;
            desc.Height = height;
            desc.Format = Format.B8G8R8A8_UNorm;
            desc.Stereo = false;
            desc.SampleDescription.Count = 1;
            desc.SampleDescription.Quality = 0;
            desc.Usage = Usage.RenderTargetOutput;
            desc.BufferCount = 2;
            desc.Scaling = Scaling.Stretch;
            desc.SwapEffect = SwapEffect.FlipSequential;
            desc.AlphaMode = AlphaMode.Ignore;
            desc.Flags = SwapChainFlags.None;
            return new SwapChain1(factory, device, hwnd, ref desc, null, null);
        }

        private static Texture2D CreateLatestTexture(Device device, int width, int height)
        {
            Texture2DDescription desc = new Texture2DDescription();
            desc.Width = width;
            desc.Height = height;
            desc.MipLevels = 1;
            desc.ArraySize = 1;
            desc.Format = Format.B8G8R8A8_UNorm;
            desc.SampleDescription.Count = 1;
            desc.SampleDescription.Quality = 0;
            desc.Usage = ResourceUsage.Default;
            desc.BindFlags = BindFlags.ShaderResource;
            desc.CpuAccessFlags = CpuAccessFlags.None;
            desc.OptionFlags = ResourceOptionFlags.None;
            return new Texture2D(device, desc);
        }

        private static void SafeDispose(IDisposable value)
        {
            if (value == null) return;
            try { value.Dispose(); } catch { }
        }
    }
}
