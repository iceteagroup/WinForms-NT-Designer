# The release tests of WinForms-NT-Designer, run by test-release.sh: the web client, the .NET tests and the VS Code
# extension (in VS Code itself, which the test downloads; on Linux with xvfb).
npm_ci() { step "npm-$1" npm ci --prefix "$2" --no-audit --no-fund; }
in_dir() { (cd "$1" && shift && "$@"); }

step shared-files tools/shared-hash.sh --check
npm_ci shared shared
npm_ci vscode hosts/vscode
step web-build npm run build --prefix shared
step build dotnet build WinFormsNT.Designer.slnx -c Release -clp:ErrorsOnly
step vscode-build npm run compile --prefix hosts/vscode

failed=
js_test web npm test --prefix shared || failed=1
for p in tests/*/*.Tests.csproj; do
	[[ $p != */WinFormsNT.Designer.Server.Tests.csproj ]] || continue
	dotnet_test "$(basename "$p" .csproj)" "$p" -c Release --no-build --blame-hang-timeout 5m --blame-hang-dump-type none || failed=1
done
# The server tests take about 40 minutes one after the other: four parts at the same time, their classes spread by number
# of tests (as in ci.yml).
server=tests/WinFormsNT.Designer.Server.Tests
step server-list dotnet test $server -c Release --no-build --list-tests
part() {
	tr -d '\r' < "$LOGS/server-list.log" | sed -n 's/^    //p' | sed 's/(.*//; s/\.[^.]*$//' | sort | uniq -c | sort -k1,1nr -k2,2 |
		awk -v k="$1" '{ b = 1; for (i = 2; i <= 4; i++) if (l[i] < l[b]) b = i; l[b] += $1
			if (b == k) printf "%sFullyQualifiedName~%s.", (c++ ? "|" : ""), $2 }'
}
parts=()
for k in 1 2 3 4; do
	dotnet_test "server-$k" $server -c Release --no-build --filter "$(part $k)" --blame-hang-timeout 5m --blame-hang-dump-type none &
	parts+=($!)
done
for id in "${parts[@]}"; do wait "$id" || failed=1; done
js_test vscode-unit npm run test:unit --prefix hosts/vscode || failed=1
[ "$SYSTEM" != Linux ] || display="xvfb-run -a"
js_test vscode in_dir hosts/vscode ${display:-} node out/test/runTests.js || failed=1
[ -z "$failed" ]
