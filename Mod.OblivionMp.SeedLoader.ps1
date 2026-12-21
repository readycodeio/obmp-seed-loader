# OblivionMp.SeedLoader, a server-only mod that seeds each new cell, and a new world, from the seed. Declarative only, no
# copying: Get-Mods (readym-gameserver/scripts/AllServerModInfo.ps1) reads it. Paths are relative to this folder;
# $Configuration is the managed configuration, from the caller.
# Optional: its seed is fetched from blob storage, and a package without the seed leaves the seed loader out.
@{
    ServerProjects   = @("OblivionMp.SnapshotLoader.Serverside/OblivionMp.SnapshotLoader.Serverside.csproj")
    Manifest         = "Content/manifest.json"
    ServerFiles      = @(
        "OblivionMp.SnapshotLoader.Serverside/bin/$Configuration/net10.0/OblivionMp.SnapshotLoader.Serverside.dll"
    )
    # Beside them in a build that is not Release, as in its package.
    ServerDebugFiles = @(
        "OblivionMp.SnapshotLoader.Serverside/bin/$Configuration/net10.0/OblivionMp.SnapshotLoader.Serverside.pdb"
    )
    Optional         = $true
    # The seed, OblivionMp.SnapshotLoader.Serverside/seed/seed.zip in Git LFS (oblivion-mod's docs/build.md, 2026-10-15-seed).
    Content          = "OblivionMp.SnapshotLoader.Serverside/seed"
}
