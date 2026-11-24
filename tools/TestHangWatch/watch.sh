#!/usr/bin/env bash
# Runs the full Release integration suite. When no new test result appears for 10 minutes, saves the thread CPU times and managed
# stacks of the test host twice, 30 s apart, then stops that test host. Build Release first.
# Usage: tools/TestHangWatch/watch.sh <output directory outside the repository>
set -u
out=${1:?usage: watch.sh <output directory>}
root=$(cd "$(dirname "$0")/../.." && pwd)
mkdir -p "$out" || exit 1
out=$(cd "$out" && pwd)
cd "$root" || exit 1
dotnet build tools/TestHangWatch/TestHangWatch.csproj -c Release -v q -nologo || exit 1
stacks=tools/TestHangWatch/bin/Release/net11.0/TestHangWatch.dll
log=$out/run.log; summary=$out/summary.txt; : > "$log"; : > "$summary"
cpu(){ powershell -NoProfile -c "(Get-Process -Id $1).Threads | Sort-Object TotalProcessorTime -Descending | Select-Object -First 8 | ForEach-Object { '{0} {1} {2}' -f \$_.Id,\$_.TotalProcessorTime,\$_.ThreadState }"; }
dotnet test Cadoryx.Tests.Integration -c Release --no-build --logger "console;verbosity=normal" > "$log" 2>&1 &
test=$!; last=0; quiet=0; hung=0
while kill -0 $test 2>/dev/null; do
  sleep 30; lines=$(wc -l < "$log")
  if [ "$lines" -gt "$last" ]; then last=$lines; quiet=0; else quiet=$((quiet+30)); fi
  if [ $quiet -ge 600 ]; then
    pid=$(powershell -NoProfile -c "(Get-Process testhost -ErrorAction SilentlyContinue | Where-Object { \$_.Path -like '*Cadoryx.Tests.Integration*' } | Select-Object -First 1).Id" | tr -d '\r')
    if [ -z "$pid" ]; then echo "quiet, but no test host was found" >> "$summary"; break; fi
    echo "HANG after $(grep -cE '^\s+(Passed|Failed) ' "$log") results; testhost $pid" >> "$summary"
    cpu "$pid" > "$out/cpu-1.txt"; dotnet "$stacks" "$pid" > "$out/stacks-1.txt" 2>&1
    sleep 30
    cpu "$pid" > "$out/cpu-2.txt"; dotnet "$stacks" "$pid" > "$out/stacks-2.txt" 2>&1
    powershell -NoProfile -c "Stop-Process -Id $pid -Force"; hung=1; break
  fi
done
wait $test; code=$?
grep -E "Total tests|^ *(Passed|Failed|Skipped):" "$log" | tr -s ' ' | tr '\n' ' ' >> "$summary"
grep -E "^\s+Failed " "$log" >> "$summary"
cat "$summary"
[ $hung -eq 1 ] && exit 2
exit $code
