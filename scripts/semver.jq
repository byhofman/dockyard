# A semver 2.0 version as a key that sorts as semver does: a release after its prereleases, numeric identifiers by value
# and before alphanumeric ones. Build metadata (+...) plays no part.
def semver_key:
  (split("+")[0]) as $s
  | ($s | index("-")) as $dash
  | (if $dash == null then $s else $s[:$dash] end | split(".") | map(tonumber)) as $core
  | (if $dash == null then null else $s[$dash + 1:] | split(".") end) as $pre
  | [$core, (if $pre == null then [[2]] else [[1]] + ($pre | map(if test("^[0-9]+$") then [0, tonumber] else [1, .] end)) end)];

def newer($a; $b): ($a | semver_key) > ($b | semver_key);
