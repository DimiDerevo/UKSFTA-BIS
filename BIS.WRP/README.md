# BIS.WRP

**Module of the UKSFTA-BIS Arma File Format Library.**

This module reads, writes, and debinarises Bohemia Interactive `.wrp` terrain files (`OPRW` and editable `8WVR`).

## Capabilities

- **OPRW Parsing (`v10`–`v25`)**: Reads binarised terrains including elevation, materials and flags, peaks, static entities, and road networks.
- **Editable `8WVR` (`EditableWrp`)**: Reads and writes unbinarised `8WVR` terrains and placed objects.
- **`ToEditableWrp()` & `WrpSidecarExtractor`**: Converts `OPRW` terrains to `8WVR` and saves `OPRW`-only metadata (`version`, `appId`, `materialFlags`, `peaks`, `Entities`, `Roads`) to `<world>.wrp.cfg`.

## ⚖ License
Licensed under the **MIT License**.
