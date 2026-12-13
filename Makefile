PLUGIN     := HoliestFluffiness
PROJ       := $(PLUGIN)/$(PLUGIN).csproj
OUT_REL    := $(PLUGIN)/bin/Release
DIST       := dist/$(PLUGIN)

# Runtime dependencies that must ship alongside the plugin dll. SoundEngine hard-depends
# on these, so a package without them silently loses every sound feature.
RUNTIME_DLLS := NAudio.Core.dll NAudio.Wasapi.dll NAudio.Vorbis.dll NVorbis.dll

# Optional release version, stamped into the DLL: make pack VERSION=1.2.3 (a leading "v" is dropped).
# Unset, the csproj's own version is used.
VERSION ?=
VERSION_ARG := $(if $(VERSION),/p:Version=$(patsubst v%,%,$(VERSION)))

.PHONY: all build lint release pack clean scan check changelog

# Default target: a lint-enforced build. `make` alone fails on style violations (unused usings, etc.),
# so the standard stays green without anyone remembering to run a separate step.
all: lint

# Fast iteration build without lint enforcement, for tight edit/build loops.
build:
	dotnet build $(PROJ)

lint:
	dotnet build $(PROJ) --no-incremental /p:EnforceCodeStyleInBuild=true /p:GenerateDocumentationFile=true /p:NoWarn=1591 /p:WarningsAsErrors=IDE0005

# Pulls the last 10 release notes into HoliestFluffiness/changelog.json so a local build shows them
# in the About page too. CI runs this before every release build.
changelog:
	python build.py changelog

release:
	dotnet build $(PROJ) -c Release $(VERSION_ARG)

# The one packing recipe: CI's release workflow runs this too, so the file list lives only here.
pack: release
	mkdir -p $(DIST)
	cp $(OUT_REL)/$(PLUGIN).dll  $(DIST)/
	cp $(OUT_REL)/$(PLUGIN).pdb  $(DIST)/ 2>/dev/null || true
	for dll in $(RUNTIME_DLLS); do cp $(OUT_REL)/$$dll $(DIST)/; done
	cp $(PLUGIN)/$(PLUGIN).json  $(DIST)/
	if [ -d $(PLUGIN)/Images ]; then cp -r $(PLUGIN)/Images $(DIST)/Images; fi
	if [ -d $(PLUGIN)/Sounds ]; then cp -r $(PLUGIN)/Sounds $(DIST)/Sounds; fi

clean:
	dotnet clean $(PROJ)
	rm -rf dist/$(PLUGIN)

# Exe path comes from GAME_PATH in SigTracker/.env (see .env.example), else the default install path.
# One-off override: make scan EXE="path/to/ffxiv_dx11.exe"
scan:
	cd SigTracker && $(MAKE) scan $(if $(EXE),EXE="$(EXE)")

check:
	cd SigTracker && $(MAKE) check
