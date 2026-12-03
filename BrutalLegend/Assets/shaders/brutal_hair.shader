// Brütal Legend hair shader — double-sided wispy strand rendering with IGN-dithered alpha, per-character color ramps, and strand normals (Borealis Slang standalone module).

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth );
#include "sbox/common_features.slangh"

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
#include "sbox/pixel.slangh"

BoolAttribute( alphatest, true );
RenderState( CullMode, NONE );

SamplerState g_sSampler0 < Filter( Anisotropic ); AddressU( WRAP ); AddressV( WRAP ); >;

CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1.00, 1.00, 1.00, 1.00 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

CreateInputTexture2D( Normal, Linear, 8, "NormalizeNormal", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
Texture2D g_tNormal < Channel( RGBA, Box( Normal ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Ramp, Srgb, 8, "None", "_ramp", ",0/,0/0", Default4( 1.00, 1.00, 1.00, 1.00 ) );
Texture2D g_tRamp < Channel( RGBA, Box( Ramp ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

float3 g_vHairColor     < Default3( 0.5, 0.5, 0.5 ); >;
float g_flRoughness     < Default1( 0.58 ); >;
float g_flAlphaTest     < Default1( 0.42 ); >;
float g_flHasNormal     < Default1( 1.0 ); >;
float g_bDxt5nm         < Default1( 1.0 ); >;

// Interleaved Gradient Noise for crisp, wispy stochastic alpha cutout (resolved smoothly by TAA).
float InterleavedGradientNoise( float2 screenPos )
{
	float3 magic = float3( 0.06711056, 0.00583715, 52.9829189 );
	return frac( magic.z * frac( dot( screenPos, magic.xy ) ) );
}

[shader( "pixel" )] float4 MainPs( PixelInput i, bool bIsFrontFace : SV_IsFrontFace ) : SV_Target0
{
	float2 uv = i.vTextureCoords.xy;
	float4 util = Tex2DS( g_tColor, g_sSampler0, uv );

	if ( g_flAlphaTest > 0.0f )
	{
		// Hard-discard transparent card margins, keep dense core solid, and IGN-dither wispy tips.
		clip( util.a - 0.08f );
		float coverage = smoothstep( 0.08f, max( g_flAlphaTest + 0.35f, 0.55f ), util.a );
		float dither = InterleavedGradientNoise( i.vPositionSs.xy );
		clip( coverage - dither * 0.92f );
	}

	Material m = Material::From( i );

	float3 baseNormal = normalize( i.vNormalWs );
	if ( !bIsFrontFace )
		baseNormal = -baseNormal;

	float3 worldNormal = baseNormal;
	if ( g_flHasNormal > 0.5f )
	{
		float4 normSample = Tex2DS( g_tNormal, g_sSampler0, uv );
		float3 nTS;
		if ( g_bDxt5nm > 0.5f )
		{
			nTS.x = normSample.a * 2.0 - 1.0;
			nTS.y = normSample.g * 2.0 - 1.0;
			nTS.z = sqrt( saturate( 1.0 - dot( nTS.xy, nTS.xy ) ) );
		}
		else
		{
			nTS = normSample.xyz * 2.0 - 1.0;
		}

		worldNormal = normalize( TransformNormal( nTS, baseNormal, i.vTangentUWs, i.vTangentVWs ) );
	}

	m.Normal = worldNormal;
	m.WorldTangentU = i.vTangentUWs;
	m.WorldTangentV = i.vTangentVWs;
	m.TextureCoords = uv;

	float3 rampColor = Tex2DS( g_tRamp, g_sSampler0, float2( util.r, 0.5 ) ).rgb;
	float strandDepth = lerp( 0.68, 1.15, util.g );
	m.Albedo = rampColor * g_vHairColor * strandDepth;

	// Higher strands catch subtle specular sheen; deeper crevices stay matte and occluded.
	m.Roughness = saturate( lerp( max( g_flRoughness + 0.18f, 0.72f ), max( g_flRoughness - 0.16f, 0.36f ), util.g ) );
	m.Metalness = 0.0f;
	m.Emission = 0.0f;
	m.AmbientOcclusion = lerp( 0.55f, 1.0f, util.g );
	m.TintMask = 1.0f;
	m.Opacity = 1.0f;
	m.Transmission = 0.0f;

	return ShadingModelStandard::Shade( i, m );
}

#endif // PS
