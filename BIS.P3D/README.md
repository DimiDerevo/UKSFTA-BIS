# BIS.P3D

**Module of the UKSFTA-BIS Arma File Format Library.**

This module reads, writes, validates, and debinarises Bohemia Interactive `.p3d` models (`ODOL` and `MLOD`).

## Capabilities

- **ODOL / MLOD Parsing & Writing**: Full support for `ODOL` (up to v75) and editable `MLOD` (`P3DM`) models.
- **`ODOL2MLOD` Debinarisation**: Restores sectional selections, per-vertex bone weights, 3-point proxy triangles (`proxy:...`), Geometry LOD `#Mass#`, `#Animation#` keyframes, `ModelInfo` `#Property#` taggs, and synthesized Memory LOD axes.
- **`ModelCfgExtractor` / `ModelCfgBuilder`**: Rebuilds `CfgSkeletons` and `CfgModels` into `model.cfg`, merges multiple models per directory, matches axes in Memory LOD, and synthesizes missing 2-point axis selections.
- **`RvmatExtractor`**: Reconstructs embedded `.rvmat` materials (shader IDs, `RenderFlags`, `Stage1..N`, `uvTransform`, `StageTI`, `surfaceInfo`).

## ⚖ License
Licensed under the **MIT License**.
