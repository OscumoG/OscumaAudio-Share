#!/usr/bin/env bash
set -euo pipefail
repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
test_classes="$(mktemp -d)"
trap 'rm -rf -- "$test_classes"' EXIT
java_source="$repo_root/android/app/src/main/java/com/oscuma/audioshare"
javac -encoding UTF-8 --release 17 -d "$test_classes" \
  "$java_source/Protocol.java" "$java_source/DuplexState.java" \
  "$java_source/LatestAudioQueue.java" "$java_source/AudioDevices.java" \
  "$java_source/AudioLevels.java" "$java_source/PcmGain.java" \
  "$java_source/AudioSharePlaybackOptions.java" "$java_source/AudioShareLoudness.java" \
  "$java_source/ConnectionMode.java" "$java_source/DirectLinkRequest.java" \
  "$java_source/Session.java" "$repo_root/tests/ProtocolSmoke.java" \
  "$repo_root/tests/JavaDuplexPeer.java" "$repo_root/tests/JavaAudioLevelsTest.java" \
  "$repo_root/tests/JavaDirectLinkTest.java" "$repo_root/tests/JavaAudioSharePlaybackTest.java"
java -cp "$test_classes" com.oscuma.audioshare.ProtocolSmoke
java -cp "$test_classes" com.oscuma.audioshare.JavaAudioLevelsTest
java -cp "$test_classes" com.oscuma.audioshare.JavaAudioSharePlaybackTest
java -cp "$test_classes" com.oscuma.audioshare.JavaDirectLinkTest
dotnet run --project "$repo_root/tests/ProtocolSmoke.csproj" -- --java-classes "$test_classes"
