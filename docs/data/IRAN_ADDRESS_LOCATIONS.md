# Iran address reference data (۱۴۰۴)

This is a **versioned offline list**, not a live government address verification
service. New addresses must select a province and a city within it. Existing
addresses are not rewritten. If an old address is not in this version, its owner
can retain the exact stored pair while editing other fields; changing either part
requires a valid listed pair. The existing row-version, ownership, CSRF, checkout,
delivery coverage and immutable historical order snapshot protections remain.
For rural addresses, the shipping city is selected and the village/route written
in the full address. The directory does not establish exact postal coverage.

## Provenance

- [Hameds/IranCountryDivisions](https://github.com/Hameds/IranCountryDivisions)
  describes this 1404 dataset as a normalized extract of the
  [Statistical Center of Iran](https://www.amar.org.ir/) annual geographical file.
  It is a third-party open-data project, not the government itself.
- Exact upstream commit:
  [300c8723c2cd3e9df4ec472ab1a112c9c45f6c83](https://github.com/Hameds/IranCountryDivisions/tree/300c8723c2cd3e9df4ec472ab1a112c9c45f6c83).
- Pinned source:
  [data/1404/iran.csv](https://raw.githubusercontent.com/Hameds/IranCountryDivisions/300c8723c2cd3e9df4ec472ab1a112c9c45f6c83/data/1404/iran.csv).
  SHA-256 `e91f31a9f0882e4e212efe138d2bd0c2518c1d63b51abd27399bf344e5db6269`.
- [Upstream metadata](https://raw.githubusercontent.com/Hameds/IranCountryDivisions/300c8723c2cd3e9df4ec472ab1a112c9c45f6c83/data/1404/metadata.json)
  reports 31 provinces, 1,481 real cities and 191 separately identified urban
  zones. The upstream project explicitly distinguishes cities from numbered
  urban zones. We took only division types 1 (province) and 5 (city), following
  the explicit ParentCountryDivisionId chain to the parent province.
- Checked source: 105,475 records including country, all 31 provinces populated,
  all 1,481 city records resolve to an ancestor province. The address schema
  stores names, not geographical IDs: 1,478 distinct province/city name pairs
  cover these records (three duplicate same-name cities within a province).
  Name normalization is NFC, standard Persian yeh/kaf, and whitespace folding.
  No coordinates, villages, numeric zones or guesses were added.
- [MIT license](https://github.com/Hameds/IranCountryDivisions/blob/300c8723c2cd3e9df4ec472ab1a112c9c45f6c83/LICENSE)
  copyright notice and full text retained in `IRAN_LOCATIONS_LICENSE.txt`, also
  copied with published application. The transformed JSON is
  `Store/Data/IranAddressLocations.json` embedded in the Store assembly.

Refresh deliberately: download a pinned newer source, verify source hash/counts
and ancestry, preserve attribution, regenerate by province/city types, update
the reviewed expected counts in the directory loader and tests, then run all
address/checkout regression checks. Do not fetch a mutable list at runtime.

## Map and postal-code lookup (not activated)

- The official Neshan example repository
  [React Neshan Maps OpenLayers](https://github.com/NeshanMaps/React-Neshan-Maps-Openlayers-Sample-Code)
  documents a map-access key and a separate service key for search/reverse
  geocoding. The official SDK page
  [platform.neshan.org/sdk/web-sdk](https://platform.neshan.org/sdk/web-sdk) was
  not accessible during this research. A future map integration needs an owner
  account, genuine domain-restricted map key, server-side reverse key, verified
  privacy/terms, quotas, service availability from the server, and explicit
  user consent before sending a selected coordinate or address.
- The National Post GNAF portal [gnaf.post.ir](https://gnaf.post.ir/) was not
  accessible during this research. Its provider-backed ten-digit postal-code
  lookup contract for this commercial site, eligibility, credentials, data
  handling and price/quotas could not be verified. Obtain the actual official
  business-service contract/API before implementation; do not scrape the
  citizen portal or guess an endpoint.
- No fake or simulated address verification, map widget, API key, external
  runtime request, or vendor tracking is included. A ten-digit postal code is
  still syntax validated as before, not represented as government verified.
