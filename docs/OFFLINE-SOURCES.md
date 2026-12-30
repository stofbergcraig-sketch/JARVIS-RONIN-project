# Offline reference sources

The reference index contains selected factual fields. RONIN writes the question wording from those fields. No pictures, book text, award citations, medical advice, real-time flight data or race commentary are included. The source snapshot is from 30 December 2026. Historical results and discoveries stop at 2025. Ask “What's your source?” immediately after a supported reference question.

| Table | Source and credit | Included fields |
| --- | --- | --- |
| Chemistry | [PubChem, US National Library of Medicine](https://pubchem.ncbi.nlm.nih.gov/periodic-table/), [CSV](https://pubchem.ncbi.nlm.nih.gov/rest/pug/periodictable/CSV) | Atomic number, symbol, British name, group classification and reported standard state |
| Awards | [Nobel Prize open data](https://nobelprize.readme.io/reference/getting-started), [JSON](https://api.nobelprize.org/v1/prize.json) | Year, category and all listed recipients. The economics award retains its separate name. |
| Motorsport | [F1DB v2026.23.0](https://github.com/f1db/f1db/releases/tag/v2026.23.0) by F1DB contributors, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | Adapted from the CSV data. Selected results and champions through 2025, using common driver names. Shared drives excluded. |
| Aviation | [OurAirports contributors](https://ourairports.com/data/), public domain | Selected medium and large airports with scheduled service, city and airport codes. Use current sources for travel. |
| Literature | [Project Gutenberg catalogue metadata](https://www.gutenberg.org/ebooks/offline_catalogs.html) | Selected titles, author credits and catalogue IDs. Editors and illustrators are not credited as the writer. No original publication dates inferred. |
| Art | [National Gallery of Art, Washington](https://www.nga.gov/artworks/free-images-and-open-access), [collection dataset](https://github.com/NationalGalleryOfArt/opendata), CC0 | Selected painting titles, attribution, object ID and single-year dates. Answers refer to objects in this collection. |
| Astronomy | [NASA Exoplanet Archive](https://exoplanetarchive.ipac.caltech.edu/docs/acknowledge.html), Planetary Systems Composite Parameters | Planet, host, discovery year and detection method. Caltech operates the archive for NASA under its Exoplanet Exploration Program. |

Rebuild with `python -I -B scripts/compile-reference.py <input-directory>`. The script verifies each original snapshot by SHA-256, then reads only specific data fields and tables. It never runs or extracts programs. Raw source archives stay outside the repository. Building or running the desktop app uses the included `core/reference.tsv` directly. Replacing a snapshot requires checking provenance, reviewing the changes and updating the pins and regression cases.

## Words and names

Definitions, synonyms, adjective and antonym links, exceptional inflections, diagrams and 6,000 vocabulary questions draw on Princeton WordNet 3.0. See the [licence](../core/WORDNET-LICENSE.txt), [database layout](https://wordnet.princeton.edu/documentation/wndb5wn) and [meaning of lexical links](https://wordnet.princeton.edu/documentation/wninput5wn). Informal language, technical abbreviations and everyday suggestions use separate RONIN tables. The [atlas credits](ATLAS.md) apply to city answers.

## Workshop references

The procedural designs are illustrative. They use simplified solids and nominal dimensions. Their names and explanations refer to the systems described in the [FAA aviation maintenance handbooks](https://www.faa.gov/regulations_policies/handbooks_manuals/aviation), NASA Glenn’s [turbofan](https://www.grc.nasa.gov/www/k-12/airplane/aturbf.html) and [axial compressor](https://www.grc.nasa.gov/www/k-12/airplane/caxial.html) guides, and the US Department of Energy’s overviews of [petrol](https://afdc.energy.gov/vehicles/how-do-gasoline-cars-work) and [battery electric](https://afdc.energy.gov/vehicles/how-do-all-electric-cars-work) cars. These are educational models and have no manufacturer tolerances or engineering certification.

The separate reference library contains 5,297 [CC0](https://creativecommons.org/publicdomain/zero/1.0/) meshes from [Papyszoo’s public-domain collection at 77343ca](https://github.com/Papyszoo/CC0-Public-Domain-Models/tree/77343cac874f06b73d16ad0063339df7c9ca254c). Original creators are [Kenney](https://kenney.nl/assets) (2,918), [The Base Mesh](https://www.thebasemesh.com/faq) (1,133), [Quaternius](https://quaternius.com/) (780) and [KayKit](https://kaylousberg.com/game-assets) (466). The catalogue displays creator attribution. The [inventory](../core/surface-library.tsv) records the title, pack, original filename stem, Git blob ID, SHA-256, mesh group count and triangle count for each entry.

RONIN keeps only transformed, centred, quantised vertex positions and triangle indices. Source textures, executable content, original animation tracks and external buffers are excluded. The viewer uses illustrative finishes, scale and separation distances. Multiple groups can move independently. A single mesh rotates as a unit. These counts include variants of the same kind of object. No mesh is described as a watertight solid or as the actual inner workings of a product.
