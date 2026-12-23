# Nothing builds this file. It holds the versions of the images CI runs as tools, one FROM line each, where Dependabot
# can see and update them (.github/dependabot.yml); tools/pin.sh reads a line by its stage name. Node is not here: it is
# the root Dockerfile's "assets" stage.

# The image scanner. Read its security advisories before taking an update (it had a compromised release in March 2026).
FROM ghcr.io/aquasecurity/trivy:0.77.0@sha256:6c905f47039ccead7e05e9c452b9a880e02d5a410d7eb6b70fa71fd9f7f54a36 AS trivy

# The database of the tests and checks: the major that production runs. A new major is done by hand.
FROM postgres:19.0@sha256:a3b48114862b375a73475637947e96ac529f8833eb805f85e9b3c7257e5f03e8 AS postgres
