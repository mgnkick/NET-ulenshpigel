# Roadmap

## Foundation
- [x] WPF shell and dark theme
- [ ] Simple / engineering mode switch
- [ ] MVVM services and view models
- [ ] Structured rotating logs

## Network diagnostics
- [ ] Interface inventory: IPv4/IPv6, gateway, DNS, DHCP, MTU, link speed
- [ ] Gateway and internet reachability
- [ ] DNS tests against system and selected resolvers
- [ ] TCP connection tests
- [ ] Routes, ARP and neighbor cache

## Route analysis
- [ ] Traceroute engine with repeated probes per hop
- [ ] Min / average / max latency and jitter
- [ ] Loss percentage with sample count and confidence caveats
- [ ] Explain ICMP rate-limiting vs actual transit loss
- [ ] Reverse DNS and optional ASN/provider enrichment
- [ ] Human-readable per-hop commentary

## Windows system diagnostics
- [ ] Service status, startup mode and dependencies
- [ ] Network device and driver inventory
- [ ] Device Manager problem codes
- [ ] Network component bindings and dependencies
- [ ] Read-only Winsock, TCP/IP and firewall inspection
- [ ] Elevated repair actions behind explicit confirmation

## Logs and release
- [ ] Structured JSONL logs with rotation
- [ ] Diagnostic session timeline
- [ ] ZIP report with manifest and redaction preview
- [ ] No silent uploads; user chooses when and where to send
- [ ] Windows CI, smoke tests, single-file win-x64 publish
- [ ] Test Windows 10/11, code signing and checksum
