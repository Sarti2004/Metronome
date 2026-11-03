using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Magnifier.Lens;

namespace Magnifier.Platform.Mac;

/// <summary>
/// Scales the captured surface with a Lanczos3 shader. A layer can only filter bilinearly, which turns thin staff
/// lines and small text to mush on a 1x display, where the source has no spare pixels. The shader ships as source
/// and compiles at runtime, so the package carries no native binary. Main thread only.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed class LensRenderer : IDisposable
{
	private const string Shader = """
		#include <metal_stdlib>
		using namespace metal;

		struct Varyings { float4 position [[position]]; float2 uv; };
		struct Source { float2 origin; float2 size; };

		vertex Varyings lens_vertex(uint id [[vertex_id]])
		{
			const float2 corner = float2((id << 1) & 2, id & 2);
			Varyings out;
			out.position = float4(corner * 2 - 1, 0, 1);
			out.uv = float2(corner.x, 1 - corner.y);
			return out;
		}

		static float lanczos3(float x)
		{
			x = abs(x);
			if (x < 1e-4) return 1;
			if (x >= 3) return 0;
			const float p = M_PI_F * x;
			return 3 * sin(p) * sin(p / 3) / (p * p);
		}

		fragment float4 lens_fragment(Varyings in [[stage_in]], texture2d<float> surface [[texture(0)]], constant Source& source [[buffer(0)]])
		{
			constexpr sampler nearest(coord::pixel, address::clamp_to_edge, filter::nearest);
			const float2 position = source.origin + in.uv * source.size - 0.5;
			const float2 base = floor(position);
			const float2 offset = position - base;

			float3 color = 0;
			float total = 0;
			for (int y = -2; y <= 3; y++)
			{
				const float weightY = lanczos3(float(y) - offset.y);
				for (int x = -2; x <= 3; x++)
				{
					const float weight = weightY * lanczos3(float(x) - offset.x);
					color += surface.sample(nearest, base + float2(x, y) + 0.5).rgb * weight;
					total += weight;
				}
			}

			return float4(saturate(color / total), 1);
		}
		""";

	private const nuint PixelFormatBgra8 = 80;
	private const nuint LoadActionClear = 2;
	private const nuint StoreActionStore = 1;
	private const nuint PrimitiveTriangle = 3;
	private static readonly MTLClearColor Background = new() { Red = 0.12, Green = 0.12, Blue = 0.13, Alpha = 1 };

	private readonly nint _device;
	private readonly nint _queue;
	private readonly nint _pipeline;
	private nint _texture;

	public LensRenderer()
	{
		using var pool = new AutoreleaseScope();
		_device = NativeApi.MTLCreateSystemDefaultDevice();
		if (_device == 0)
		{
			throw new InvalidOperationException("This Mac has no Metal device.");
		}

		_queue = Objc.Send(_device, Objc.Sel("newCommandQueue"));
		var source = Objc.SendString(Objc.Class("NSString"), Objc.Sel("stringWithUTF8String:"), Shader);
		var library = Objc.Send(_device, Objc.Sel("newLibraryWithSource:options:error:"), source, 0, out var error);
		if (library == 0)
		{
			throw new InvalidOperationException($"The lens shader did not compile: {ObjcBlock.ReadError(error)}");
		}

		var vertex = Objc.Send(library, Objc.Sel("newFunctionWithName:"), Objc.SendString(Objc.Class("NSString"), Objc.Sel("stringWithUTF8String:"), "lens_vertex"));
		var fragment = Objc.Send(library, Objc.Sel("newFunctionWithName:"), Objc.SendString(Objc.Class("NSString"), Objc.Sel("stringWithUTF8String:"), "lens_fragment"));

		var descriptor = Objc.Send(Objc.Send(Objc.Class("MTLRenderPipelineDescriptor"), Objc.Sel("alloc")), Objc.Sel("init"));
		Objc.SendVoid(descriptor, Objc.Sel("setVertexFunction:"), vertex);
		Objc.SendVoid(descriptor, Objc.Sel("setFragmentFunction:"), fragment);
		var attachment = Objc.Send(Objc.Send(descriptor, Objc.Sel("colorAttachments")), Objc.Sel("objectAtIndexedSubscript:"), (nuint)0);
		Objc.SendVoid(attachment, Objc.Sel("setPixelFormat:"), PixelFormatBgra8);

		_pipeline = Objc.Send(_device, Objc.Sel("newRenderPipelineStateWithDescriptor:error:"), descriptor, out error);
		Objc.Release(descriptor);
		Objc.Release(vertex);
		Objc.Release(fragment);
		Objc.Release(library);
		if (_pipeline == 0)
		{
			throw new InvalidOperationException($"The lens pipeline could not be created: {ObjcBlock.ReadError(error)}");
		}
	}

	/// <summary>A layer that shows what this renders. The caller owns the retained result.</summary>
	public nint CreateLayer()
	{
		var layer = Objc.Retain(Objc.Send(Objc.Class("CAMetalLayer"), Objc.Sel("layer")));
		Objc.SendVoid(layer, Objc.Sel("setDevice:"), _device);
		Objc.SendVoid(layer, Objc.Sel("setPixelFormat:"), PixelFormatBgra8);
		Objc.SendVoid(layer, Objc.Sel("setOpaque:"), true);

		// Matches the capture, so colors in the lens equal colors in the window.
		var colorSpace = NativeApi.CGColorSpaceCreateWithName(NativeApi.ColorSpaceSrgb);
		Objc.SendVoid(layer, Objc.Sel("setColorspace:"), colorSpace);
		NativeApi.CGColorSpaceRelease(colorSpace);
		return layer;
	}

	public void SetSurface(nint surface)
	{
		using var pool = new AutoreleaseScope();
		var descriptor = Objc.Send(
			Objc.Class("MTLTextureDescriptor"),
			Objc.Sel("texture2DDescriptorWithPixelFormat:width:height:mipmapped:"),
			PixelFormatBgra8,
			NativeApi.IOSurfaceGetWidth(surface),
			NativeApi.IOSurfaceGetHeight(surface),
			false);

		Objc.Release(_texture);
		_texture = Objc.Send(_device, Objc.Sel("newTextureWithDescriptor:iosurface:plane:"), descriptor, surface, (nuint)0);
	}

	public void Render(nint layer, LensRect surfaceRect, LensRect destination, double scale)
	{
		var drawable = Objc.Send(layer, Objc.Sel("nextDrawable"));
		if (drawable != 0)
		{
			var buffer = Encode(Objc.Send(drawable, Objc.Sel("texture")), surfaceRect, destination, scale);
			Objc.SendVoid(buffer, Objc.Sel("presentDrawable:"), drawable);
			Objc.SendVoid(buffer, Objc.Sel("commit"));
		}
	}

	/// <summary>Draws into any render target, returning the uncommitted command buffer.</summary>
	public unsafe nint Encode(nint target, LensRect surfaceRect, LensRect destination, double scale)
	{
		var pass = Objc.Send(Objc.Class("MTLRenderPassDescriptor"), Objc.Sel("renderPassDescriptor"));
		var attachment = Objc.Send(Objc.Send(pass, Objc.Sel("colorAttachments")), Objc.Sel("objectAtIndexedSubscript:"), (nuint)0);
		Objc.SendVoid(attachment, Objc.Sel("setTexture:"), target);
		Objc.SendVoid(attachment, Objc.Sel("setLoadAction:"), LoadActionClear);
		Objc.SendVoid(attachment, Objc.Sel("setStoreAction:"), StoreActionStore);
		Objc.SendVoid(attachment, Objc.Sel("setClearColor:"), Background);

		var buffer = Objc.Send(_queue, Objc.Sel("commandBuffer"));
		var encoder = Objc.Send(buffer, Objc.Sel("renderCommandEncoderWithDescriptor:"), pass);
		if (_texture != 0)
		{
			Objc.SendVoid(encoder, Objc.Sel("setRenderPipelineState:"), _pipeline);
			Objc.SendVoid(encoder, Objc.Sel("setViewport:"), new MTLViewport
			{
				OriginX = destination.X * scale,
				OriginY = destination.Y * scale,
				Width = destination.Width * scale,
				Height = destination.Height * scale,
				ZNear = 0,
				ZFar = 1,
			});
			Objc.SendVoid(encoder, Objc.Sel("setFragmentTexture:atIndex:"), _texture, (nuint)0);

			var source = stackalloc float[] { (float)surfaceRect.X, (float)surfaceRect.Y, (float)surfaceRect.Width, (float)surfaceRect.Height };
			Objc.SendVoid(encoder, Objc.Sel("setFragmentBytes:length:atIndex:"), (nint)source, (nuint)(4 * sizeof(float)), (nuint)0);
			Objc.SendVoid(encoder, Objc.Sel("drawPrimitives:vertexStart:vertexCount:"), PrimitiveTriangle, (nuint)0, (nuint)3);
		}

		Objc.SendVoid(encoder, Objc.Sel("endEncoding"));
		return buffer;
	}

	public void Dispose()
	{
		Objc.Release(_texture);
		Objc.Release(_pipeline);
		Objc.Release(_queue);
		Objc.Release(_device);
	}
}
