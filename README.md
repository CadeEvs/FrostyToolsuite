> [!NOTE]
> This branch is for the unfinished Frosty v1.0.7, not the latest version. It is not maintained.
>
> To download latest stable version, go to [Release](https://github.com/CadeEvs/FrostyToolsuite/releases).
> 
> Active development has moved to [Frosty v2](https://github.com/FrostyToolsuite/FrostyToolsuite).

# Frosty Toolsuite
The most advanced modding platform for games running on DICE's Frostbite game engine.

## Setup

> [!TIP]
> Only build the projects themselves, never the solution.

1. [Install Git - GitHub Git Guides](https://github.com/git-guides/install-git)
2. [Cloning a repository - GitHub Docs](https://docs.github.com/repositories/creating-and-managing-repositories/cloning-a-repository)
3. [Get started with .NET Framework - Microsoft Learn](https://learn.microsoft.com/dotnet/framework/get-started/)

> [!IMPORTANT]
> Solution file is located under `FrostyEditor/FrostyEditor.sln`

## License & Legal

Original source code in this repository is licensed under the [GNU General Public License v3.0](./LICENSE).

### Summary

> [!CAUTION]
> This section is provided for general summary purposes only, not an official legal text.

You can freely fork Frosty, make changes, compile and share the executables, as long as you open source your version under the same GPL v3.0 and rename modified builds so they don't look official.

### Exclusions

The following components included in this repository and in release builds are not licensed under the GPL v3.0 and remain subject to their respective licenses:

- Libraries and executables under `*/ThirdParty/`, and `Shaders/fxc.exe`.

- Embedded third-party source including hash implementations under `FrostyHash/`.

- Icons provided by [Icons8](https://icons8.com).

- Game artwork banners, prebuilt game profile SDK assemblies, reflection string tables, and game-derived preview data.

See [FrostyEditor/Credits.txt](./FrostyEditor/Credits.txt) and [FrostyModManager/Credits.txt](./FrostyModManager/Credits.txt) for third-party copyright notices and mandatory license disclosures.

### Additional Permission

As a special exception under Section 7 of the GPL v3.0, you are allowed to compile, link, combine, and distribute this software with:

1. Precompiled third-party libraries and helper binaries located in folders named `ThirdParty/` (including proprietary or custom-licensed SDKs and legacy precompiled helper binaries whose source code is not in this repository), as well as prebuilt game profile SDK assemblies.

2. External game or middleware runtime libraries loaded dynamically from local game installation.

This exception waives the GPL v3.0 Corresponding Source requirement for those excluded components when distributing Frosty binaries, provided you comply with the GPL v3.0 for the rest of the software and follow each excluded component's own license terms.

### Trademarks

The names *Frosty*, *Frosty Toolsuite*, *Frosty Tool Suite*, *The Frosty Development Team*, *Frosty Editor*, and *Frosty Mod Manager*, along with official project logos and branding, are not licensed under the GPL v3.0.

Modified redistributions, forks, and plugins must not present themselves as official Frosty releases without prior permission from the maintainers.

### Disclaimer

Frosty Toolsuite is an independent community project and is not affiliated with, endorsed by, or sponsored by Electronic Arts Inc. (EA), EA Digital Illusions CE AB (DICE), or their licensors.

All game key art, titles, logos, underlying Frostbite type schemas, and derived data remain the intellectual property of EA, its studios, and their respective licensors.

Prebuilt profile assemblies and reflection metadata are included solely for interoperability.
