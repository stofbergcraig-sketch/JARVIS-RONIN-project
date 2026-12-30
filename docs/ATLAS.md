# RONIN offline atlas

This atlas is an illustrative world map. It cannot establish borders, property lines, navigation, flight progress or current conditions. Country labels and outlines use the Natural Earth 1:50 million dataset and its treatment of disputed areas. A pin marks a city, airport or map label coordinate. It is not your computer's location.

* Made with [Natural Earth](https://www.naturalearthdata.com/about/terms-of-use/), public domain. Natural Earth II 3.2.0 relief with water was sampled onto the sphere. Country geometry from 5.1.2 has been rounded to a thousandth of a degree. The relief depicts idealised land cover.
* [GeoNames](https://www.geonames.org/export/) cities, regions and countries, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Downloaded 19 December 2026. Selected fields, aliases and province names were merged into a local index. Coverage includes capitals and many places over 15,000 residents. Population only ranks matches.
* [OurAirports](https://ourairports.com/data/) public domain. Snapshot 19 December 2026, selected scheduled airport entries with IATA codes. No flight or timetable feed.
* [Unicode CLDR 48](https://github.com/unicode-org/cldr/releases/tag/release-48) zone mappings, Unicode License v3 included as UNICODE-LICENSE.txt. The time shown uses the PC clock and available local time-zone rules.
* Day and night are approximate, based on [NOAA solar equations](https://gml.noaa.gov/grad/solcalc/solareqns.PDF). Straight-line surface distances use a [spherical great circle](https://www.movable-type.co.uk/scripts/latlong.html) with mean radius 6,371 km.
* Explicit current weather requests use [Open-Meteo](https://open-meteo.com/) under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), free for non-commercial use. Weather estimates are shown with the source time.

## Data sources

* [NE2_50M_SR_W.zip](https://naturalearth.s3.amazonaws.com/50m_raster/NE2_50M_SR_W.zip)
* [ne_50m_admin_0_countries.geojson](https://raw.githubusercontent.com/nvkelso/natural-earth-vector/v5.1.2/geojson/ne_50m_admin_0_countries.geojson)
* [Natural Earth 5.1.2 map units at 1:50 million](https://raw.githubusercontent.com/nvkelso/natural-earth-vector/v5.1.2/geojson/ne_50m_admin_0_map_units.geojson) and [1:10 million](https://raw.githubusercontent.com/nvkelso/natural-earth-vector/v5.1.2/geojson/ne_10m_admin_0_map_units.geojson). These public-domain files provide additional label points in `core/Atlas.cs` for territories absent from the country polygons and for the four countries of the UK. The 1:10 million points cover Gibraltar, Bouvet Island and Wake Atoll. Wake represents one member of the US Minor Outlying Islands. The labels add no boundaries. The picker lists the 249 ISO alpha-2 entries plus Kosovo (XK).
* [cities15000.zip](https://download.geonames.org/export/dump/cities15000.zip)
* [countryInfo.txt](https://download.geonames.org/export/dump/countryInfo.txt)
* [windowsZones.xml](https://raw.githubusercontent.com/unicode-org/cldr/release-48/common/supplemental/windowsZones.xml)
* [LICENSE](https://raw.githubusercontent.com/unicode-org/cldr/release-48/LICENSE)
* [airports.csv](https://davidmegginson.github.io/ourairports-data/airports.csv)
* [admin1CodesASCII.txt](https://download.geonames.org/export/dump/admin1CodesASCII.txt)

## Reproduce

The compact index and relief are kept with the renderer. Ordinary builds require no maps download. For regeneration, place the above exact releases in local/ronin-tools/atlas, verify the pins in scripts/compile-atlas.py and scripts/sample-relief.ps1, then run python -I scripts/compile-atlas.py and pwsh -NoProfile -File scripts/sample-relief.ps1. Upstream daily files change. Review changes and permissions before pinning a different revision. No external tile server, geolocation permission, sign-in or startup service is required.
