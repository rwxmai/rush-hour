# CI and draft releases

Pushes and pull requests check the simulation, XML, package layout and NuGet restore. The simulation tests use a fake city. Test the mod in game before publishing.

## Enable the Windows build

In Settings → Secrets and variables → Actions, set the variable `GAME_REFS_REPO` to the name of a private repository you control, including the owner (e.g. `rwxmai/cities-references`). Set the secret `GAME_REFS_TOKEN` to a fine-grained token with read-only contents access to that repository alone.

Use authorized Cities: Skylines 1 reference assemblies. The build expects `Assembly-CSharp.dll`, `ColossalManaged.dll`, `ICities.dll` and `UnityEngine.dll` at the root of its default branch. Keep them out of the mod repository and release ZIP.

Once configured, pushes to main and the owner’s same-repository pull requests also compile and package the mod. Push a version tag on the current main commit to create a draft with the ZIP attached.

```sh
git tag v0.1.0
git push origin v0.1.0
```

A version tag fails without the references. To draft locally instead, sign in with GitHub CLI and run `pwsh build.ps1 -Managed "/path/to/Cities_Data/Managed" -Draft 0.1.0` from a clean checkout of the current main commit.
