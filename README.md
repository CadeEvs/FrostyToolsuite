# FrostyToolsuite
The most advanced modding platform for games running on DICE's Frostbite game engine.

## Setup

1. Download Git https://git-scm.com/download/win.
2. Create an empty folder, go inside it, right click an empty space and hit "Git Bash Here". That should open up a command prompt.
3. Press the green "Code" button in the repository and copy the text under "HTTPS".
4. Type out ``git clone -b 1.0.6 <HTTPS code>`` in the command prompt and hit enter. This should clone the project files into the folder.
5. Open the solution (found under FrostyEditor) with Visual Studio 2019, and make sure the project is set to ``DeveloperDebug`` and ``x64``. Close out of retarget window if prompted.
6. Only build the projects themselves, never the solution.

## License & Legal

Original source code in this repository is licensed under the [GNU General Public License v3.0](./LICENSE.txt).

### Explain like I’m 8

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

You may distribute resulting binaries without providing Corresponding Source for those excluded components, as long as you comply with the GPL v3.0 for the rest of the software.

### Trademarks

The names *Frosty*, *Frosty Toolsuite*, *Frosty Tool Suite*, *The Frosty Development Team*, *Frosty Editor*, and *Frosty Mod Manager*, along with official project logos and branding, are not licensed under the GPL v3.0.

Modified redistributions, forks, and plugins must not present themselves as official Frosty releases without prior permission from the maintainers.

### Disclaimer

Frosty Toolsuite is an independent community project and is not affiliated with, endorsed by, or sponsored by Electronic Arts Inc. (EA), EA Digital Illusions CE AB (DICE), or their licensors.

All game key art, titles, logos, underlying Frostbite type schemas, and derived data remain the intellectual property of EA, its studios, and their respective licensors.

Prebuilt profile assemblies and reflection metadata are included solely for interoperability.
