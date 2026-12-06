// Baldur's Gate 3 hair & beard shader (CHAR_Hair):
// Uses ID_Depth_Root_Alpha_MSKA (R=Strand ID, G=Depth, B=Root-to-Tip, A=Alpha)
// with double-sided alpha cutout, strand variation, depth AO, root darkening, and SkinnedModelRenderer.Tint dyeing.
import sbox.surface.v1;

[Features( FeatureSet.None ), AlphaTest, TwoSided, VertexLayout( VertexLayout.Sbox )]
public struct Bg3Hair : ISurface
{
	[Sampler( Filter.Anisotropic, Address.Wrap )] SamplerState g_AnisoWrap;

	[Group( "BG3 Hair" )] Texture2D Mska;
	[Group( "BG3 Hair" )] Texture2D Normal;

	[Group( "Color" )] float3 HairColor = float3( 0.22, 0.14, 0.09 );
	[Group( "Color" )] float3 HighlightColor = float3( 0.35, 0.24, 0.16 );
	[Group( "Color" )] float3 GrayingColor = float3( 0.73, 0.73, 0.73 );
	[Group( "Color" )] float HighlightIntensity = 0.0;
	[Group( "Color" )] float GrayingIntensity = 0.0;
	[Group( "Color" )] float IdContrast = 0.45;
	[Group( "Color" )] float DepthContrast = 0.55;
	[Group( "Color" )] float HairRoughness = 0.42;

	[Group( "Flags" )] bool HasMska = false;
	[Group( "Flags" )] bool HasNormal = false;
	[Group( "Flags" )] bool NormalInAlpha = true;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv;

		// ID_Depth_Root_Alpha_MSKA: R=Strand ID, G=Depth (0 inner -> 1 outer), B=Root-to-Tip, A=Alpha.
		float4 mska = HasMska ? i.Sample( Mska, uv, g_AnisoWrap ) : float4( 0.5, 0.8, 0.5, 1.0 );

		// If SkinnedModelRenderer.Tint is set to anything other than pure white, use it directly as the hair dye color
		// so any BG3 hair can be dyed silver-white, blonde, jet-black, or red in the Inspector or code.
		float3 tint = i.VertexTint.rgb;
		bool hasCustomTint = any( abs( tint - float3( 1.0, 1.0, 1.0 ) ) > 0.005 );
		float3 baseColor = hasCustomTint ? tint : HairColor;

		// Natural salt-and-pepper / silver graying driven by BG3 Graying_Intensity + per-strand ID.
		if ( GrayingIntensity > 0.001 )
		{
			float grayMask = saturate( ( GrayingIntensity - ( 1.0 - mska.r ) * 0.55 ) * 1.8 );
			baseColor = lerp( baseColor, GrayingColor, grayMask * saturate( GrayingIntensity * 1.2 ) );
		}

		// Per-strand ID luminance variation (R).
		float strandVar = lerp( 1.0 - IdContrast * 0.45, 1.0 + IdContrast * 0.45, mska.r );
		// Depth shading (G): inner hair cards darker, outer strands brighter.
		float depthShade = lerp( 1.0 - DepthContrast * 0.65, 1.0, saturate( mska.g ) );
		// Root-to-tip shading (B): subtly darker at roots, slightly brighter toward tips.
		float rootShade = lerp( 0.55, 1.08, smoothstep( 0.0, 0.45, mska.b ) );

		float3 albedo = baseColor * strandVar * depthShade * rootShade;
		if ( HighlightIntensity > 0.001 )
			albedo = lerp( albedo, HighlightColor * strandVar * depthShade, saturate( mska.b * HighlightIntensity ) );

		float3 worldNormal = i.Normal;
		if ( HasNormal )
		{
			float4 nrm = i.Sample( Normal, uv, g_AnisoWrap );
			float3 ts;
			if ( NormalInAlpha )
			{
				ts = float3( nrm.a, nrm.g, 0 ) * 2.0 - 1.0;
				ts.z = sqrt( saturate( 1.0 - dot( ts.xy, ts.xy ) ) );
			}
			else
			{
				ts = nrm.rgb * 2.0 - 1.0;
			}
			worldNormal = i.ToWorld( normalize( ts ) );
		}

		o.Albedo = saturate( albedo );
		o.Opacity = mska.a;
		o.AlphaTestReference = 0.35;
		o.AntiAliasedEdgeStrength = 1.0;
		o.Normal = worldNormal;
		o.Roughness = clamp( HairRoughness + 0.25 + ( 0.5 - mska.r ) * 0.12, 0.58, 0.90 );
		o.Metalness = 0.0;
		// Darken indirect sky specular on dark/inner hair cards so jet-black hair doesn't frost over from F0=0.04 sky reflections.
		float hairLuma = dot( baseColor, float3( 0.299, 0.587, 0.114 ) );
		float specOcc = lerp( 0.25, 1.0, saturate( hairLuma * 2.5 ) );
		o.AmbientOcclusion = saturate( lerp( 0.35, 1.0, mska.g ) * lerp( 0.65, 1.0, smoothstep( 0.0, 0.35, mska.b ) ) * specOcc );
	}
}
