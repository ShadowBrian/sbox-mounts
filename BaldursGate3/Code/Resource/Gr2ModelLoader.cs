using BaldursGate3.Formats;

namespace BaldursGate3;

/// <summary>Converts one GR2 file into an s&amp;box model on first use.</summary>
public sealed class Gr2ModelLoader( string path ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		try
		{
			var watch = System.Diagnostics.Stopwatch.StartNew();
			var data = Host.ReadFile( path );
			if ( data is null )
				return null;

			var read = watch.ElapsedMilliseconds;
			var animations = Host.ResolveAnimations( path );
			var model = Gr2Model.Build( data, path, ( meshName, index ) => Host.ResolveMaterial( path, meshName, index ), animations );
			Log.Info( $"[bg3] {System.IO.Path.GetFileName( path )}: read={read}ms build={watch.ElapsedMilliseconds - read}ms meshes={model?.MeshCount ?? 0} mats={model?.Materials.Length ?? 0} anims={animations?.Count ?? 0}" );

			return model;
		}
		catch ( System.Exception ex )
		{
			Log.Warning( $"[bg3] {path}: {ex.GetType().Name}: {ex.Message}" );
			return null;
		}
	}
}
