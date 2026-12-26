# STAND-INS — DO NOT SHIP

Unit and weapon portraits in the HUD roster and the command weapon cards
come from the StrategicSymbols atlas (SVG source in `docs-rts/symbols/`,
packed by `Tools/build_symbol_atlas.py`), not from files in this folder.
No AI-generated art ships, and deleted AI portrait textures must not
be re-added: use the atlas symbols for any new unit or weapon portrait.

Rules for this folder until real art exists:

1. New files must be PNG (alpha channel) for anything on a billboard.
2. No spaces in filenames; use `Title_Case_With_Underscores`.
3. AI-generated placeholders are allowed during development only, per the
   root README: every AI-created or AI-modified asset must be tagged in
   this file, and all of them must be replaced by paid, human-created
   art if the project goes beyond an experiment.

## Terrain textures

The source archives and imported albedos use [CC0 1.0 Universal](https://creativecommons.org/publicdomain/zero/1.0/). Rough vegetation uses a darker grayscale copy of its original albedo.

| Asset | Provider | Scene use |
| --- | --- | --- |
| [dirt](https://polyhaven.com/a/dirt) | Poly Haven | Open ground |
| [tarred_gravel](https://polyhaven.com/a/tarred_gravel) | Poly Haven | Packed ground and roads |
| [rock_ground](https://polyhaven.com/a/rock_ground) | Poly Haven | Rough ground |
| [Ground003](https://ambientcg.com/view?id=Ground003) | ambientCG | Light vegetation |
| [Ground037](https://ambientcg.com/view?id=Ground037) | ambientCG | Thick vegetation |
| [Ground027](https://ambientcg.com/view?id=Ground027) | ambientCG | Unassigned |
| [sandy_gravel_02](https://polyhaven.com/a/sandy_gravel_02) | Poly Haven | Unassigned |

## Metal texture credits

- **Dark gray stainless** (`Dark_grey_stainless_steel_heavily_scratched_worn_indented_top_edge_metal_surface_texture.jpg`) by Sisters.seamless, own work. Used on prototype vehicle hulls and weapon mounts. [Wikimedia Commons](https://commons.wikimedia.org/wiki/Special:Redirect/page/122348498) | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/).
- **Brushed metal** (`Brushedmetal.jpg`) by Aidan.Sullivan at English Wikibooks. [Wikimedia Commons](https://commons.wikimedia.org/wiki/Special:Redirect/page/8728185) | [CC BY-SA 3.0](https://creativecommons.org/licenses/by-sa/3.0/).
EngineeringVehicle prefab and Engineer materials are development placeholders only. Replace before shipping.
