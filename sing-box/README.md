# Tunnel component: sing-box 1.14.4-sc1

The launcher's optional game tunnel runs [sing-box](https://github.com/SagerNet/sing-box) (GPL-3.0). The service downloads
it as `sc-tunnel-<version>.zip` (`sing-box.exe` + `libcronet.dll` from the official 1.14.4 release) from the list the
launcher verifies with our signature.

Since 1.14.4-sc1 `sing-box.exe` is the official sing-box 1.14.4 with **one change** in its dependency
[sing-quic](https://github.com/SagerNet/sing-quic): `hysteria2-ordered-datagrams.patch`.

**Why.** The Hysteria2 client handled every received datagram in its own goroutine, so packets that arrive in the same
millisecond were often handed on out of order (about 15 % of the packets of a recorded battle, always neighbours).
Games count such late packets as lost: players saw 2-5 % packet loss in game although the network lost nothing. With the
change the client handles datagrams in arrival order, as the server side already does. Replaying a recorded battle
through Hysteria2: 0 reordered, 0 lost (was ~230 reordered per 1500 packets).

**Build it yourself:** `powershell -File build.ps1` (git + Go 1.26.10). The build uses the official tags and flags of
sing-box (`release/DEFAULT_BUILD_TAGS_WINDOWS`, `release/LDFLAGS`, `-trimpath`), so the same toolchain should give the
same file; the GitHub Actions job `sing-box` builds it on every push and prints its SHA-256.
