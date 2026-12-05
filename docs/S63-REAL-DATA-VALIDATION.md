# S-63 real-data validation

The automated test suite uses synthetic records and cryptographic test vectors. It does not establish compatibility with a distributor's production exchange set or IHO trust-anchor approval.

## Required controlled test material

Obtain an authorized, current test exchange set directly from an ENC data supplier. Keep all material outside Git and CI logs:

- encrypted base cell and every sequential update, with matching signature files;
- current PERMIT.TXT, PRODUCTS.TXT, SERIAL.ENC and applicable CATALOG.031;
- the supplier-provided IHO.CRT and the independently published IHO Scheme Administrator public-key reference;
- the OEM/hardware provisioning data required by the supplier's S-63 service level.

Never commit permits, certificates, decrypted cells, hardware IDs, private keys, or licensed ENC data. Do not substitute generated credentials or public sample cells for licensed S-63 material.

## Manual acceptance sequence

1. Obtain the IHO certificate fingerprint and DSA public key Y independently from the IHO Scheme Administrator. Enter the independently verified SHA-256 certificate fingerprint in the S-63 import dialog; the verifier rejects a certificate whose bytes do not match that pin. Then verify the certificate validity period and compare its DSA public key Y with the independent reference. Do not approve based only on a certificate filename or an in-app confirmation prompt.
2. Load the base cell, permit, product list, serial file, catalog records and matching signature.
3. Verify signature, permit/hardware binding, decryption and decompression. The desktop decryptor enforces a 256 MiB encrypted-input limit and a 512 MiB decompressed-cell limit to protect memory; supplier datasets exceeding these bounds require an explicit engineering review rather than bypassing the limits.
4. Apply updates in strict sequence and confirm edition/update values against CATALOG.031 and PRODUCTS.TXT.
5. Confirm stale/expired permit and missing-update warnings are surfaced; an out-of-date cell must not be treated as suitable for primary navigation.
6. Compare feature counts, spatial records, representative points/lines/areas, soundings and attributes against the supplier's reference viewer or validation report.
7. Repeat with a deliberately invalid signature, wrong permit/server, expired permit, missing update, reordered update and mismatched catalog entry. Each must fail closed or raise the documented warning.

Record the test date, application commit, Windows version, supplier test-set identifier, cell edition/update and pass/fail observations in a controlled test report. Do not include the licensed cell or permit contents in that report.

## Release qualification

A successful unit-test/CI run is not a production S-63 qualification. Release notes must state whether the above real-data acceptance sequence has been completed and by whom. Until then, describe S-63 support as implementation under validation and do not claim IHO certification or suitability for primary navigation.
