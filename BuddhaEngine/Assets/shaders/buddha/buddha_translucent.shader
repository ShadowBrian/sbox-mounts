// Brütal Legend translucent shader — alpha blended rendering for veils, dresses, glass, and tears (Borealis Slang standalone module).

#include "sbox/pass.slangh"

Mode( Forward );
#include "sbox/common_features.slangh"

#define S_TRANSLUCENT 1
#define CUSTOM_MATERIAL_INPUTS
#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	return FinalizeVertex( i );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
#define DEPTH_STATE_ALREADY_SET 1
#define BLEND_MODE_ALREADY_SET 1
#include "sbox/pixel.slangh"

RenderState( DepthEnable, true );
RenderState( DepthFunc, GREATER_EQUAL );
RenderState( DepthWriteEnable, false );
RenderState( CullMode, NONE );
RenderState( BlendEnable, true );
RenderState( SrcBlend, SRC_ALPHA );
RenderState( DstBlend, INV_SRC_ALPHA );
RenderState( BlendOp, ADD );

SamplerState g_sSampler0 < Filter( Anisotropic ); AddressU( WRAP ); AddressV( WRAP ); >;

CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1.00, 1.00, 1.00, 1.00 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

CreateInputTexture2D( Normal, Linear, 8, "NormalizeNormal", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
Texture2D g_tNormal < Channel( RGBA, Box( Normal ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

float g_flRoughness     < Default1( 0.2 ); >;
float g_flMetalness     < Default1( 0.0 ); >;
float g_flOpacity       < Default1( 1.0 ); >;
float3 g_vColorTint     < Default3( 1.0, 1.0, 1.0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Material m = Material::From( i );

	float2 uv = i.vTextureCoords.xy;
	float4 texColor = Tex2DS( g_tColor, g_sSampler0, uv );

	m.Albedo = texColor.rgb * g_vColorTint;
	m.Normal = normalize( i.vNormalWs );
	m.TextureCoords = uv;

	m.Roughness = saturate( g_flRoughness );
	m.Metalness = saturate( g_flMetalness );
	m.Emission = 0.0f;
	m.AmbientOcclusion = 1.0f;
	m.TintMask = 1.0f;
	m.Opacity = saturate( texColor.a * g_flOpacity );
	m.Transmission = 0.0f;

	return ShadingModelStandard::Shade( i, m );
}

#endif // PS
