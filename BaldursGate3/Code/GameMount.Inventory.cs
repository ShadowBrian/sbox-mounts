using System;

namespace BaldursGate3;

public partial class GameMount
{
	/// <summary>
	/// Logs the shape of the package contents — top level folders, extensions and a few
	/// example paths — so the game's file layout can be studied from the editor console.
	/// </summary>
	void ReportInventory()
	{
		Log.Info( $"[bg3] {_paks.Count} package(s), {_files.Count:N0} file(s)." );

		foreach ( var pak in _paks )
			Log.Info( $"[bg3] {pak.FileName}: LSPK v{pak.Version}, priority {pak.Priority}{(pak.Solid ? ", solid" : "")}, {pak.Count:N0} file(s)" );

		var roots = _files.Keys
			.Select( path => path.Split( '/' )[0] )
			.GroupBy( root => root, StringComparer.OrdinalIgnoreCase )
			.OrderByDescending( group => group.Count() )
			.Take( 25 );

		foreach ( var root in roots )
			Log.Info( $"[bg3] /{root.Key}: {root.Count():N0}" );

		var extensions = _files.Keys
			.Select( path => Path.GetExtension( path ).ToLowerInvariant() )
			.GroupBy( extension => extension, StringComparer.OrdinalIgnoreCase )
			.OrderByDescending( group => group.Count() )
			.Take( 25 );

		foreach ( var extension in extensions )
			Log.Info( $"[bg3] {extension.Key}: {extension.Count():N0}" );

		foreach ( var extension in new[] { ".gr2", ".gtp", ".dds", ".lsx", ".lsf", ".loca", ".wem", ".bank", ".ems", ".lsj" } )
		{
			var samples = _files.Keys
				.Where( path => path.EndsWith( extension, StringComparison.OrdinalIgnoreCase ) )
				.Take( 3 )
				.ToArray();

			if ( samples.Length > 0 )
				Log.Info( $"[bg3] {extension} e.g. {string.Join( ", ", samples )}" );
		}
	}
}
