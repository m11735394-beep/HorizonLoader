# Official TLDModLoader files

Mirrored from KolbenLP's public WorkshopDatabase8.6 branch. See upstream.json for the exact source commit, paths and SHA-256 hashes.

- TLDLoader.dll is the classic managed loader assembly.
- TLDLoader_Core/ and TLDLoader_Settings/ contain Unity resource bundles extracted from the official patcher archive.
- ModLoader/ contains the separately unpacked upstream Workshop helper package; it is not copied into the game installation.

This upstream release does not publish version.dll. HorizonLoader installs the managed loader and resources under TheLongDrive_Data/Managed.

Upstream: https://gitlab.com/KolbenLP/WorkshopTLDMods
