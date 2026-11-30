# components.json with $c's release $v (tag $t, requirements $r) recorded; see update-index.sh.
include "semver";

({ version: $v, tag: $t } + (if $r == null then {} else { requires: $r } end)) as $entry
| (.[$c] // null) as $current
| ($current | if . == null then null else del(.prerelease) end) as $stable
| ($current.prerelease // null) as $pre
# An index written before prereleases were kept apart may hold one as the entry itself.
| (if $stable != null and ($stable.version | contains("-")) then [null, $stable] else [$stable, $pre] end) as [$stable, $pre]
| (if ($v | contains("-")) then
     [$stable, (if $pre == null or newer($v; $pre.version) then $entry else $pre end)]
   else
     [(if $stable == null or newer($v; $stable.version) or $v == $stable.version then $entry else $stable end), $pre]
   end) as [$stable, $pre]
| ($pre | if . != null and $stable != null and (newer(.version; $stable.version) | not) then null else . end) as $pre
| .[$c] = (if $stable == null then { prerelease: $pre } else $stable + (if $pre == null then {} else { prerelease: $pre } end) end)
