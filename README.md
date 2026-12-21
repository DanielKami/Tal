# TAL — Crystallographic Application

**Version 3.8.1** · Home page: https://dkami.umcs.pl/tal/ · More details: https://zenodo.org/records/24380586

TAL is a Windows program for viewing and analysing crystal structures (CIF, SHELX RES/INS, PDB, MOL/MOL2, XYZ, Gaussian):
3D structure view, symmetry and packing, hydrogen bonds and contacts, Hirshfeld surfaces and fingerprint plots, cavities
and crystal channels, molecular surfaces, the reciprocal lattice, powder diffraction (X-ray, neutron, electron), crystal morphology (BFDH),
structure and polymorph comparison, cell and symmetry checks, aromaticity (HOMA), structures from the Crystallography
Open Database, POV-Ray figures and MACE energies and forces. The full documentation is in
[`Tal/help.html`](Tal/help.html) (in the program: Help → Contents, F1).

## What's new in 3.8.1

- **Large multi-structure CIFs:** a file with many `data_` blocks is listed from the block headers only (cell, space group, formula, name); a structure is read when it is opened. Files with about a hundred structures no longer freeze TAL. With more than 10 structures the Structures window lists them and TAL offers to open the first one instead of opening all.
- **Powder diffraction for neutrons and electrons:** radiation switch X-ray / Neutron / Electron. Neutrons use the coherent scattering lengths (Sears 1992 / NIST; D for atoms labelled D…) with a wavelength comparable to X-rays (presets 1.5406 Å = Cu Kα, 0.7107 Å = Mo Kα, 1.594, 1.798 Å …, or any value); electrons use Mott–Bethe scattering factors, the relativistic wavelength of the accelerating voltage (60–300 kV presets) and keep the same d range. No polarization factor for neutrons and electrons.
- **Isotropic / anisotropic ADP:** new check box *Isotropic ADP (Uiso / Ueq)*; when it is off, the anisotropic Uij of the CIF are used, rotated for every symmetry image. The plot, the status line and the CSV export state the radiation, wavelength / energy and the ADP model with atom counts.
- **No overlapping controls:** new layout of the Powder Diffraction window; fixes in the Lighting, Atom Display, Unit Cell, Auto-Rotate, Cavity Settings, Display Options, H-Bond Settings, Labels and Overlay windows; windows built in code (COD, Crystal Calculations, Aromaticity, Morphology, Compare Structures, Cell and Symmetry Check, Reciprocal Lattice, Molecular Surface, Setting Invariance, VdW analysis setup, Symmetry Replication) now scale with the display (125 %, 150 %).
- **About:** testing also by dr Armand Budzianowski (NCBJ).
- **Unit tests** for the radiation types, the anisotropic structure factor and the CIF header reader.

## What's new in 3.8.0

- **Bonds of hydrogen atoms.** A poorly refined hydrogen atom, or poorly placed neighbouring atoms, no longer gives a hydrogen bonded to two atoms: the hydrogen is bonded to the nearer atom only. Bridging hydrogen atoms in boranes (B–H–B) and in metal hydrides keep all their bonds, and disordered parts each keep their own bond. Unit tests added (`HydrogenPartnersTests`).
- **About window:** testing by dr Urszula Maciołek.

## What's new in 3.7.9

Mainly a maintenance release with corrections to crystal channels, transparency and the POV-Ray export.

- **Channels and cavities:** channel ribbons are drawn inside the channels, not in front of them; the cavity surface and the channel volumes shown together cover each other correctly from every direction.
- **Partially occupied atoms:** in the space-filling (CPK) style the opacity of an atom follows its occupancy; in POV-Ray images these atoms are no longer black.
- **POV-Ray, what you see is what you export:** channels and the cavity surface are exported according to the options selected in the view, also when several structures are open.
- **POV-Ray lighting:** cavities, channels and molecular surfaces are lit from both sides by both lights, as on the screen; shadows are uniform across the whole crystal, and many transparent layers no longer give black spots.
- **More complete POV-Ray export:** symmetry elements (axes with arrowheads and symbols, mirror and glide planes, inversion centres), double and triple bonds, aromatic rings, short contacts, force arrows and the topology colours of cavities.
- **Faster channel search** (branches and loops, especially in large voids) and a new **channel smoothing** slider in Cavity Settings that works without repeating the search.

## What's new in 3.7.8

- **Reciprocal lattice in 3D** (Calculate → Reciprocal Lattice…): model intensities or measured SHELX .hkl data, resolution shells, a check of systematic absences and the first Brillouin zone.
- **Crystal channels** (Cavity Settings → Channel Paths): all channels along a, b and c with their branches (forks, junctions, loops), limiting diameters and centred paths, drawn as volumes through the whole unit cell and coloured by the free diameter with an on-screen legend.
- **Molecular surface** (Calculate → Molecular Surface…): a smooth surface over the van der Waals spheres, coloured by element, molecule, charge, hydrophobicity, electrostatic potential (ESP) and other atom properties.
- **Molecules in the crystal morphology:** the predicted crystal can be filled with whole molecules to show which groups terminate each face; a slider sets the crystal size in unit cells.
- **Comparing structures and polymorphs** (Calculate → Compare Structures…): crystal packing similarity (n of N molecules, RMSD, overlay view, PDB export) and Hirshfeld fingerprint difference plots.
- **Cell and symmetry check** (Calculate → Cell and Symmetry Check…): Niggli reduced cell, lattice symmetry, search for missed symmetry and comparison of unit cells.
- **Crystallography Open Database** (File → Open from COD…): open structures by COD ID or by a search (text, formula, elements, space group).
- **Hirshfeld surfaces:** electrostatic potential from partial charges, a choice of colour maps and a colour legend; smooth charge and hydrophobicity maps, CrystalExplorer d_norm without seams.
- **POV-Ray and screenshots:** channels and the molecular surface are exported; POV-Ray export and screenshots also work in the crystal morphology window.
- **Progress bar:** all long calculations show their progress (0–100 % and the current stage) in the status bar.

## Earlier versions

<details>
<summary>3.7.7 and 3.7.6</summary>

### What's new in 3.7.7

- **Cavity analysis aligned with the article (pl5058, Acta Cryst. A):** multi-scale descriptors f_collapse, I_frag, Ω_Q, Ψ_H, α_polar and Z̄_eff computed exactly as Eq. 17–22, from the surface points of the voids; one MinVoidVolume (1 Å³) everywhere, reports give N_void and V for V ≥ 1 Å³ and for all components.
- **New report header:** TAL version, CCDC number from the CIF, space group and Hall symbol, all parameters of Table 1, grid N and actual steps, S_raw / S_smoothed; equation numbers next to every descriptor; no unsupported interpretations.
- **Cavity Report settings dialog:** voxel size (with the expected number of voxels), atom model — VdW spheres, thermal ellipsoids (ADP) or both runs one after another — and the scale range f_max, f_min, Δf; the save dialog (TXT, HTML or both) opens at the end of each run.
- **Faster, visible VdW analysis:** progress and timing of every scale in the Debug window, parallel surface-property mapping, SDF on all cores but one, channel search with a heap-based weighted A*.
- **Fixes:** sphere packing fraction and usable volume ≤ void volume, channel diameters from the same SDF as the largest sphere, cell crossings of channels, bend angle (formerly "helicity"), surface points taken from the triangles of each void, "voids per step" table follows the scanned f.
- **Setting invariance test** (Window → Setting Invariance Test): the same structure in two space-group settings (e.g. P2₁/c ↔ P2₁/n) must give the same voids and descriptors; synthetic and real-structure checks.
- **Same numbers on every Windows locale:** reports, logs and exports always use the decimal point.
- **Aromaticity (HOMA):** Advanced → Aromaticity, with TLS libration correction and fused ring systems.
- **Unit tests** (Tal.Tests, in the solution) for HOMA, the multi-scale descriptors and setting invariance.

### What's new in 3.7.6

- **No more freezing:** Hirshfeld surfaces, cavity detection, the VdW cavity report and MACE calculations run in the background; the Hirshfeld view can be rotated while a surface is being calculated.
- **Lower CPU/GPU load:** the 3D views are redrawn only when something changes.
- **Faster display switching:** charges, hydrophobicity and molecule detection are reused; Structure Info builds its sections on demand.
- **Space-group settings corrected:** P2/n, P2/a, P2₁/b, Pnam and all six settings of Pnma; new C2/n and the Cc settings A1n1 / A1a1; setting transformations no longer invert non-centrosymmetric structures.
- **SHELX .res/.ins:** LATT/SYMM read and written as SHELX does; exported files have the correct Z, UNIT, occupancies on special positions and SHELXL-compatible atom names. CIF export writes Z.
- **Crystal morphology:** BFDH with Donnay–Harker extinction rules (optional), habit classification from the crystal shape, the predicted crystal keeps its symmetry.
- **Hirshfeld surfaces:** choice of d_norm definition (smooth soft-min or nearest atoms as in CrystalExplorer), density parameters under *Advanced settings*, molecule drawn as in the main window.
- **Fixes:** Cavity smoothing kept after the VdW report, About window and startup screen, all interface texts in English.

</details>

## Download and installation

TAL is installed with a Windows installer, available in two editions:

| Edition | Contents | Download |
|---|---|---|
| **Full** (with MACE), about 4.2 GB | TAL + MACE worker `evaluate_energy.exe` + all five MACE models | Zenodo: [doi.org/10.5281/zenodo.24648018](https://doi.org/10.5281/zenodo.24648018) |
| **Standard** (without MACE) | TAL without *Crystal Calculations* (MACE) — everything else works | [Dropbox](https://www.dropbox.com/scl/fo/2r3fplb8p72xr5dxe4yfc/AGp1jdmk6BRaP8CTFl6QrrI?rlkey=n53xvje8wt747aoo2kw9dpv6z&st=ubrbn1et&dl=0) |
| **Microsoft Store** | standard edition (without MACE), installed from the Store; the Store version may lag behind the installers | [TAL for crystallography](https://apps.microsoft.com/detail/9p5s7xtx025v) |

**Full edition from Zenodo:** the installer is split into four files — `TAL_Setup.exe`, `TAL_Setup-1.bin`,
`TAL_Setup-2.bin` and `TAL_Setup-3.bin`. Download **all four into the same folder** and run `TAL_Setup.exe`.

Both installers put TAL into `C:\Program Files\TAL` (administrator rights required) and add a Start-menu entry and a
desktop shortcut. Uninstalling also removes `tal_settings.json` and the `Content` folder (and, in the full edition,
the MACE files).

**Adding MACE later:** copy `evaluate_energy.exe` and the `.pt` model files from the full edition (see
[MACE](#mace-separate-add-on-about-4-gb)) into the TAL installation folder.

## Microsoft Store package (MSIX)

The folder `TAL.Package` is a Windows Application Packaging Project that builds the Store package of the
standard edition (no MACE). It needs the Visual Studio component *MSIX Packaging Tools*.

1. *File → Add → Existing Project…* → `TAL.Package\TAL.Package.wapproj` (once; then save the solution).
2. Copy `sto_atoms_neutral.json`, `sto_atoms_cation.json`, `sto_atoms_anion.json` and `splash.png` into
   `TAL.Package\AppFiles\` (`help.html` is taken from `Tal\help.html` automatically).
3. Right-click `TAL.Package` → *Publish → Associate App with the Store…* → choose *TAL for crystallography*.
   This writes the package identity (Name, Publisher) and the publisher display name (*Kamsoft*) into
   `Package.appxmanifest`.
4. Set the version in `Package.appxmanifest` (e.g. 3.8.1.0; the fourth number must be 0).
5. *Publish → Create App Packages… → Microsoft Store*, platform **x64**, configuration Release → upload the
   `.msixupload` to Partner Center.

In the package the program folder is read-only, so TAL keeps `tal_settings.json` in `%LOCALAPPDATA%\Tal`
when it runs from the Store package (`Core/AppPaths.cs`); a normal installation keeps it next to `Tal.exe`.

## Requirements

- Windows 10 or 11, 64-bit, graphics card with DirectX 11.
- If TAL does not start and Windows reports that .NET is missing: install the
  [.NET 8 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0).
- MACE: runs on the CPU; an NVIDIA graphics card (CUDA) makes it faster.
- To build from source: Visual Studio 2022 (Community is enough).

## Building with Visual Studio 2022

1. **Install Visual Studio 2022** with the workload **.NET desktop development** (it includes the .NET 8 SDK).
   Keep Visual Studio up to date: the project targets `net8.0-windows10.0.26100.0`, which an old .NET 8 SDK does not know.
2. **Get the sources:**
   ```
   git clone https://github.com/DanielKami/Tal.git
   ```
3. **Open `Tal.sln`.** The solution also lists the project `BenchmarkSuite1`, which is not in this repository —
   Visual Studio shows it as unavailable. Ignore it, or right-click it → *Remove*.
4. **NuGet packages** are downloaded automatically on the first build (*Tools → Options → NuGet Package Manager*:
   "Allow NuGet to download missing packages" must be on). Nothing has to be installed by hand:

   | Package | Version | Used for |
   |---|---|---|
   | `DockPanelSuite` | 3.1.1 | dockable windows |
   | `DockPanelSuite.ThemeVS2015` | 3.1.1 | window theme |
   | `MonoGame.Framework.WindowsDX` | 3.8.5.1 | 3D graphics (DirectX) |
   | `MonoGame.Content.Builder.Task` | 3.8.4.1 | builds `Tal/Content/Content.mgcb` (models, fonts, shaders) |

   The MonoGame content builder uses the local .NET tool `dotnet-mgcb` 3.8.5.1 listed in `.config/dotnet-tools.json`.
   It is restored automatically; if the build reports that `mgcb` cannot be found, run once in the repository folder:
   ```
   dotnet tool restore
   ```
5. **Build:** startup project **Tal**, configuration **Release**, *Build → Build Solution*. The project always builds a
   64-bit program (`PlatformTarget x64`), also with the solution platform *Any CPU*.
6. The program is created in `Tal\bin\Release\net8.0-windows10.0.26100.0\Tal.exe` (Debug: `Tal\bin\Debug\...`).

Unit tests (optional, xUnit): `dotnet test Tal\Tal.Tests\Tal.Tests.csproj` (HOMA, multi-scale cavity descriptors,
setting invariance, coordinate covariances, Cromer–Mann tables, reflection geometry, hydrogen bonding partners,
X-ray / neutron / electron scattering with anisotropic ADPs, CIF header reader).

## Files to add next to Tal.exe

These files are **not** created by the build. Copy them into the folder with `Tal.exe` (the output folder above,
or the folder where you install the program):

| File | Needed for | Without it |
|---|---|---|
| `help.html` (copied by the build from `Tal/help.html`) | Help → Contents (F1) | "Help file not found" |
| `sto_atoms_neutral.json`, `sto_atoms_cation.json`, `sto_atoms_anion.json` | Hirshfeld surfaces with the STO (Slater-type orbital) electron density; may also be in a subfolder `Data\` or `STO\` | Hirshfeld uses the simpler Gaussian density |
| `splash.png` | picture on the startup screen and in the About window | dark background only |
| MACE package (below) | *Advanced → Crystal Calculations* | the window reports that the model or `evaluate_energy.exe` is missing |

Settings are stored in `tal_settings.json`, created next to `Tal.exe` on first use.

## MACE (separate add-on, about 4 GB)

MACE (a machine-learning interatomic potential: energies and forces in the crystal) is a large add-on — the
worker with its PyTorch runtime and the model files take about **4 GB** — so it is **not part of this repository**.
It is included in the **full edition** of the installer ([Zenodo](https://doi.org/10.5281/zenodo.24648018)).
TAL runs without it; only *Advanced → Crystal Calculations* needs it.

For the standard edition or a build from source, put these files into the folder with `Tal.exe`:

| File | Role |
|---|---|
| `evaluate_energy.exe` | worker started by TAL (PyInstaller build of [`Tal/Python/evaluate_energy.py`](Tal/Python/evaluate_energy.py)) |
| `mace_off23_medium.pt` | default model (MACE-OFF23 medium, organic molecules) |
| `mace_off23_small.pt`, `mace_off23_large.pt` | optional MACE-OFF23 models |
| `mace_mp0_medium.pt`, `mace_mp0_large.pt` | optional MACE-MP-0 models (materials) |

Only the models you select in the window are needed. The worker uses an NVIDIA GPU (CUDA) when available, otherwise
the CPU; the Debug window shows which one. Building the worker yourself: [`Tal/Python/README_MACE.md`](Tal/Python/README_MACE.md).

MACE: I. Batatia, D. P. Kovács, G. N. C. Simm, C. Ortner, G. Csányi, arXiv:2206.07697, https://github.com/ACEsuit/mace

## Repository layout

| Folder | Contents |
|---|---|
| `Tal/Core` | symmetry operations and settings, SHELX LATT/SYMM, math helpers |
| `Tal/Parsers`, `Tal/Saver` | file reading and writing (CIF, RES/INS, PDB, MOL, XYZ, …) |
| `Tal/Calculate`, `Tal/Cavity`, `Tal/Hirshfeld`, `Tal/SurfaceMap`, `Tal/Morphology`, `Tal/Powder diffraction` | calculations |
| `Tal/Reciprocal`, `Tal/Lattice` | reciprocal lattice; Niggli cell, lattice symmetry, missed symmetry |
| `Tal/Compare`, `Tal/Overlay` | structure and polymorph comparison, molecule overlay |
| `Tal/Database` | Crystallography Open Database client |
| `Tal/Screen export` | POV-Ray export and screenshots |
| `Tal/Diagnostics` | progress reporting, logging, setting invariance test |
| `Tal/GUI`, `Tal/Info`, `Tal/DrawMethods` | windows and 3D drawing |
| `Tal/Content` | MonoGame content (models, fonts, shaders) |
| `Tal/Python` | source of the MACE worker |
| `Tal/Tal.Tests` | unit tests |

## License

Academic / non-commercial license — see [LICENSE.txt](LICENSE.txt).
© 2026 Daniel M. Kamiński, Lublin, Poland · daniel.kaminski@umcs.pl
