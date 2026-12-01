using System;
using System.Runtime.InteropServices;
using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using UnityEngine.Rendering;
using Device = SharpDX.Direct3D11.Device;
using Texture2D = SharpDX.Direct3D11.Texture2D;
using UEngine = UnityEngine;

namespace CodeWalker.Rendering
{
    // CodeWalker has its own immediate context. Only the native render-thread callback
    // touches Unity's immediate context, and it never changes Unity's bound state.
    public sealed class DXManager : IDisposable
    {
        public Device device { get; private set; }
        public DeviceContext context { get; private set; }
        public Texture2D backbuffer { get; private set; }
        public Texture2D depthbuffer { get; private set; }
        public RenderTargetView targetview { get; private set; }
        public DepthStencilView depthview { get; private set; }
        public int multisamplecount => 1;
        public int multisamplequality => 0;
        public UEngine.RenderTexture OutputTexture { get; private set; }

        private Texture2D shared;
        private KeyedMutex producer;
        private ViewportF viewport;
        private IntPtr transfer;
        private CommandBuffer submit;

        public void Init(int width, int height)
        {
            if (OutputTexture != null) throw new InvalidOperationException("DXManager is already initialized.");
            if (UEngine.SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
                throw new NotSupportedException("The CodeWalker render target requires Unity Direct3D 11. Start Unity with -force-d3d11.");

            try
            {
                OutputTexture = new UEngine.RenderTexture(new UEngine.RenderTextureDescriptor(width, height)
                {
                    graphicsFormat = UEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm,
                    depthBufferBits = 0, msaaSamples = 1, volumeDepth = 1, mipCount = 1,
                    dimension = TextureDimension.Tex2D, useMipMap = false
                });
                OutputTexture.name = "CodeWalker world";
                OutputTexture.wrapMode = UEngine.TextureWrapMode.Clamp;
                OutputTexture.filterMode = UEngine.FilterMode.Bilinear;
                if (!OutputTexture.Create()) throw new InvalidOperationException("Unity could not allocate the map render target.");
                IntPtr destination = OutputTexture.GetNativeTexturePtr();
                if (destination == IntPtr.Zero) throw new InvalidOperationException("Unity did not create a D3D11 texture.");

                // The native pointer is borrowed from UEngine. The SharpDX wrapper owns this extra reference.
                Marshal.AddRef(destination);
                using (var unityTexture = new Texture2D(destination))
                // DeviceChild owns its cached Device wrapper and releases it with the texture.
                using (var dxgi = unityTexture.Device.QueryInterface<SharpDX.DXGI.Device>())
                using (var adapter = dxgi.Adapter)
                {
                    device = new Device(adapter, DeviceCreationFlags.BgraSupport, FeatureLevel.Level_11_0);
                }
                context = device.ImmediateContext;
                var desc = new Texture2DDescription
                {
                    Width = width, Height = height, MipLevels = 1, ArraySize = 1,
                    Format = Format.R8G8B8A8_UNorm, SampleDescription = new SampleDescription(1, 0),
                    Usage = ResourceUsage.Default, BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource
                };
                backbuffer = new Texture2D(device, desc);
                targetview = new RenderTargetView(device, backbuffer);
                desc.OptionFlags = ResourceOptionFlags.SharedKeyedmutex;
                shared = new Texture2D(device, desc);
                producer = shared.QueryInterface<KeyedMutex>();
                desc.Format = Format.D32_Float;
                desc.OptionFlags = ResourceOptionFlags.None;
                desc.BindFlags = BindFlags.DepthStencil;
                depthbuffer = new Texture2D(device, desc);
                depthview = new DepthStencilView(device, depthbuffer);
                viewport = new ViewportF(0, 0, width, height, 0, 1);

                using (var surface = shared.QueryInterface<SharpDX.DXGI.Resource>())
                    Marshal.ThrowExceptionForHR(CreateTransfer(destination, surface.SharedHandle, out transfer));
                submit = new CommandBuffer { name = "Copy CodeWalker world to Unity texture" };
                submit.IssuePluginEventAndData(GetCopyEvent(), 0, transfer);
                SetDefaultRenderTarget(context);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        // Call after the original renderer completes a frame, before the Unity camera samples OutputTexture.
        public bool Publish()
        {
            if (transfer == IntPtr.Zero) throw new InvalidOperationException("DXManager has no active render target.");
            Marshal.ThrowExceptionForHR(GetTransferStatus(transfer));
            int result = producer.Acquire(0, 0).Code;
            if (result == 258) return false; // Unity is still consuming the previous frame.
            if (result != 0) throw new InvalidOperationException("Acquire CodeWalker frame failed: " + result);
            try
            {
                context.CopyResource(backbuffer, shared);
                context.Flush();
            }
            catch
            {
                producer.Release(0);
                throw;
            }
            producer.Release(1);

            // The queued callback owns an independent reference, including both native textures.
            RetainTransfer(transfer);
            try
            {
                UEngine.Graphics.ExecuteCommandBuffer(submit);
            }
            catch
            {
                ReleaseTransfer(transfer);
                throw;
            }
            return true;
        }

        public void ClearRenderTarget(DeviceContext ctx)
        {
            ctx.ClearRenderTargetView(targetview, new Color4(0.2f, 0.4f, 0.6f, 1f));
            ClearDepth(ctx);
        }

        public void ClearDepth(DeviceContext ctx) => ctx.ClearDepthStencilView(depthview, DepthStencilClearFlags.Depth, 0f, 0);

        public void SetDefaultRenderTarget(DeviceContext ctx)
        {
            ctx.OutputMerger.SetRenderTargets(depthview, targetview);
            ctx.Rasterizer.SetViewport(viewport);
        }

        public void Dispose()
        {
            submit?.Release();
            submit = null;
            if (transfer != IntPtr.Zero) ReleaseTransfer(transfer);
            transfer = IntPtr.Zero;
            context?.ClearState();
            depthview?.Dispose();
            depthbuffer?.Dispose();
            targetview?.Dispose();
            backbuffer?.Dispose();
            producer?.Dispose();
            shared?.Dispose();
            context?.Dispose();
            device?.Dispose();
            context = null;
            device = null;
            if (OutputTexture != null) UEngine.Object.Destroy(OutputTexture);
            OutputTexture = null;
        }

        private const string Bridge = "CodeWalkerD3D11";
        [DllImport(Bridge)] private static extern int CreateTransfer(IntPtr destination, IntPtr sharedHandle, out IntPtr result);
        [DllImport(Bridge)] private static extern IntPtr GetCopyEvent();
        [DllImport(Bridge)] private static extern int GetTransferStatus(IntPtr transfer);
        [DllImport(Bridge)] private static extern void RetainTransfer(IntPtr transfer);
        [DllImport(Bridge)] private static extern void ReleaseTransfer(IntPtr transfer);
    }
}
