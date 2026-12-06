# BIS.RTM

**Module of the UKSFTA-BIS Arma File Format Library.**

This module reads, writes, and debinarises Bohemia Interactive `.rtm` skeletal animations (`RTM_0101`, `RTM_MDAT`, and binarised `BMTR`).

## Capabilities

- **RTM (`RTM_0101` + `RTM_MDAT`)**: Reads and writes unbinarised keyframe animations, displacement vectors, `walkcycles`/`animlength` metadata, and step keystones.
- **RTMB (`BMTR`)**: Reads binarised LZO-compressed skeletal animations (`v2`–`v5`).
- **`RtmDebinarizer`**: Converts `BMTR` local bone transforms into hierarchical world-space `RTM_0101` (+ `RTM_MDAT`) animations and generates companion `.rtm.cfg` metadata files.
- **`SkeletonDefinition` & `BuiltInSkeletons`**: Parses `CfgSkeletons` from `model.cfg`, selects the best matching skeleton, and includes the built-in `OFP2_ManSkeleton` hierarchy.

## ⚖ License
Licensed under the **MIT License**.
