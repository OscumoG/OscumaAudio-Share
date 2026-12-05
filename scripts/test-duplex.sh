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
  "$java_source/DspSettings.java" "$java_source/AudioProcessingOptions.java" \
  "$java_source/DspMeterSnapshot.java" "$java_source/Pcm16Dsp.java" \
  "$java_source/SessionStatistics.java" "$java_source/TelemetryProbe.java" \
  "$java_source/AudioQualitySettings.java" "$java_source/AudioPacketEncoder.java" "$java_source/AudioPacketDecoder.java" \
  "$repo_root"/third_party/concentus/java/org/concentus/*.java \
  "$java_source/WebUiPolicy.java" "$java_source/DeviceAudioOptions.java" "$java_source/WavRecording.java" \
  "$java_source/PairingRequest.java" "$java_source/PendingAudioPermission.java" \
  "$java_source/RememberedPeer.java" "$java_source/PeerEncryption.java" \
  "$java_source/AudioSharePlaybackOptions.java" "$java_source/AudioShareLoudness.java" \
  "$java_source/ConnectionMode.java" "$java_source/DirectLinkRequest.java" \
  "$java_source/Session.java" "$repo_root/tests/ProtocolSmoke.java" \
  "$repo_root/tests/JavaDuplexPeer.java" "$repo_root/tests/JavaAudioLevelsTest.java" \
  "$repo_root/tests/JavaDspTest.java" \
  "$repo_root/tests/JavaOpusCodecTest.java" \
  "$repo_root/tests/JavaWebUiPolicyTest.java" \
  "$repo_root/tests/JavaRememberedPeerTest.java" \
  "$repo_root/tests/JavaDirectLinkTest.java" "$repo_root/tests/JavaAudioSharePlaybackTest.java"
java -cp "$test_classes" com.oscuma.audioshare.ProtocolSmoke
java -cp "$test_classes" com.oscuma.audioshare.JavaAudioLevelsTest
java -cp "$test_classes" com.oscuma.audioshare.JavaDspTest
java -cp "$test_classes" com.oscuma.audioshare.JavaOpusCodecTest
java -cp "$test_classes" com.oscuma.audioshare.JavaWebUiPolicyTest
java -cp "$test_classes" com.oscuma.audioshare.JavaRememberedPeerTest
java -cp "$test_classes" com.oscuma.audioshare.JavaAudioSharePlaybackTest
java -cp "$test_classes" com.oscuma.audioshare.JavaDirectLinkTest
dotnet run --project "$repo_root/tests/ProtocolSmoke.csproj" -- --java-classes "$test_classes"
