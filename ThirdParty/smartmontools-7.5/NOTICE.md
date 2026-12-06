## smartmontools 7.5

DriveWell bundles the upstream Windows `smartctl.exe` 7.5 utility and its `drivedb.h` database to read ATA/SATA, SCSI/SAS, NVMe, and supported USB-bridge SMART data. Upstream: <https://github.com/smartmontools/smartmontools>, release tag `RELEASE_7_5`.

The bundled smartmontools binary is licensed under GNU GPL version 2 only. The accompanying `COPYING.txt` contains the license; `smartmontools-7.5-source.tar.gz` contains the corresponding upstream source archive. See `AUTHORS.txt`, `README.txt`, and `NEWS.txt` for project credits and release information.

The source archive was obtained from the official upstream tag URL:
<https://github.com/smartmontools/smartmontools/archive/refs/tags/RELEASE_7_5.tar.gz>

SHA-256:

- `smartctl.exe`: `B5DB94E5082C042BE44994B7A4FA8F7B5C8E713B2AB1C9A560D8F7A7995EA27D`
- source archive: `EF721052992F2F6A57B369DA625ABD8DC30417E7A1E7234857619F8FC43FD4BC`

DriveWell launches `smartctl` in read-only query mode. It does not run SMART self-tests or change drive settings.
