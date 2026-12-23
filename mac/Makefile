# make build   builds/build-NN/$(APP_NAME).app with the next free number (never overwrites)
# make run     the same, then quits the running app and opens the new one
# make test    unit tests and the end-to-end engine test
# make screens / make window / make polish / make motion / make proofs-1.1   development renders, from the separate RenderScreens tool
# make dist    the signed release zip and its SHA-256 in dist/ (never overwrites)
# The display name lives here and nowhere else.
# macOS keys Accessibility and Microphone grants to the bundle id and signing identity, and the
# data folder and settings to the bundle id, so changing either after release costs users both.

APP_NAME     := Cypher
BUNDLE_ID    := ai.volvex.cypher
VERSION      := 1.2
SIGN_NAME    := Cypher Signing

NEXT_BUILD   := $(shell n=1; while [ -e builds/build-$$(printf %02d $$n) ]; do n=$$((n+1)); done; printf build-%02d $$n)
LAST_BUILD   := $(shell ls -d builds/build-* 2>/dev/null | sort | tail -n 1 | xargs basename 2>/dev/null)
BUILD        ?= $(NEXT_BUILD)
BUILD_NUMBER := $(shell echo $(BUILD) | sed 's/^build-0*//')

OUT  := builds/$(BUILD)
APP  := $(OUT)/$(APP_NAME).app
TMP  := .build/app-staging
# Folder for development renders: the newest build unless BUILD is given.
RENDER_OUT := builds/$(if $(filter command line,$(origin BUILD)),$(BUILD),$(LAST_BUILD))

# Use full Xcode even when xcode-select points at the Command Line Tools.
export DEVELOPER_DIR ?= /Applications/Xcode.app/Contents/Developer

# Matches the running app's executable, whichever build folder it came from.
PROCESS := /$(APP_NAME)\.app/Contents/MacOS/$(APP_NAME)$$

# Hardened runtime: no code injection or unsigned libraries in a process that holds the
# Microphone and Accessibility grants. Under it the microphone needs the audio-input
# entitlement, the only one the app uses. Neither changes the designated requirement, so
# existing permissions stay valid.
SIGN_FLAGS := --force --options runtime --entitlements Resources/entitlements.plist

.PHONY: build test screens window polish motion proofs-1.1 run clean dist

# Release build, then an unsigned .app bundle in $(1) with CFBundleVersion $(2).
# Shared by `build` and `dist`; each signs the result its own way.
define assemble
	swift build -c release --product Dictation
	rm -rf "$(1)" && mkdir -p "$(1)/$(APP_NAME).app/Contents/MacOS" "$(1)/$(APP_NAME).app/Contents/Resources"
	cp .build/release/Dictation "$(1)/$(APP_NAME).app/Contents/MacOS/$(APP_NAME)"
	sed -e 's/__APP_NAME__/$(APP_NAME)/g' -e 's/__BUNDLE_ID__/$(BUNDLE_ID)/g' \
	    -e 's/__VERSION__/$(VERSION)/g' -e 's/__BUILD_NUMBER__/$(2)/g' \
	    Resources/Info.plist > "$(1)/$(APP_NAME).app/Contents/Info.plist"
	@# Only the one pair the app plays (made by scripts/build_sounds.py); the older click files in
	@# Resources/Sounds are not shipped.
	cp Resources/Sounds/start.wav Resources/Sounds/stop.wav "$(1)/$(APP_NAME).app/Contents/Resources/"
	@# App icon and menu bar glyph, finished art from Resources/Icons. Assets.car (CFBundleIconName) is
	@# the same icon in Apple's layered format: with only AppIcon.icns, macOS 27 puts a light plate
	@# behind the 16 px icon in Finder lists. After editing Resources/AppIcon.icon, recompile it with
	@#   xcrun actool Resources/AppIcon.icon --compile <temp dir> --app-icon AppIcon --platform macosx
	@#     --minimum-deployment-target 15.0 --output-partial-info-plist <temp dir>/partial.plist
	@# and copy only Assets.car here; the app itself still loads our AppIcon.icns.
	cp Resources/Icons/* "$(1)/$(APP_NAME).app/Contents/Resources/"
	@# The binary links FluidAudio (Apache-2.0), whose licence must travel with it.
	cp LICENSE THIRD-PARTY-NOTICES.md "$(1)/$(APP_NAME).app/Contents/Resources/"
endef

build:
	@if [ -e "$(APP)" ]; then echo "$(APP) already exists; builds are never overwritten."; exit 1; fi
	$(call assemble,$(TMP),$(BUILD_NUMBER))
	@# A stable local identity keeps macOS permissions across rebuilds; ad hoc otherwise.
	@if security find-identity -p codesigning | grep -q "\"$(SIGN_NAME)\""; then \
		echo "Signing with $(SIGN_NAME)"; \
		codesign $(SIGN_FLAGS) --sign "$(SIGN_NAME)" "$(TMP)/$(APP_NAME).app"; \
	else \
		echo "Signing ad hoc (run scripts/make-signing-identity.sh once to keep permissions across builds)"; \
		codesign $(SIGN_FLAGS) --sign - "$(TMP)/$(APP_NAME).app"; \
	fi
	mkdir -p "$(OUT)" && mv "$(TMP)/$(APP_NAME).app" "$(APP)"
	@echo "Built $(APP)"

# Swap to a fresh build. `build` runs first and must succeed; only then is the running app
# asked to quit (SIGTERM, which it treats like Quit: an unfinished dictation is still pasted).
run: build
	@if pgrep -f "$(PROCESS)" >/dev/null; then \
		echo "Quitting the running $(APP_NAME)"; \
		pkill -TERM -f "$(PROCESS)"; \
		for i in $$(seq 1 50); do pgrep -f "$(PROCESS)" >/dev/null || break; sleep 0.2; done; \
	fi
	open "$(APP)"
	@echo "Running $(APP)"

test:
	swift test

# Renders every screen of the real views to PNG (development aid).
screens:
	swift build -c release --product RenderScreens
	APP_NAME="$(APP_NAME)" APP_VERSION="$(VERSION)" RESOURCES_DIR="$(CURDIR)/Resources/Icons" .build/release/RenderScreens screens "$(RENDER_OUT)/screens"

# The window in every state plus the redesign's proof sheets (before-after, tab overlay), into WINDOW_OUT.
WINDOW_OUT ?= handoff/window-v2
window:
	swift build -c release --product RenderScreens
	APP_NAME="$(APP_NAME)" APP_VERSION="$(VERSION)" RESOURCES_DIR="$(CURDIR)/Resources/Icons" .build/release/RenderScreens window "$(WINDOW_OUT)"

# Everything outside the main window in every state: setup window, menu, menu bar icon, messages.
POLISH_OUT ?= handoff/polish-v1
polish:
	swift build -c release --product RenderScreens
	APP_NAME="$(APP_NAME)" APP_VERSION="$(VERSION)" RESOURCES_DIR="$(CURDIR)/Resources/Icons" .build/release/RenderScreens polish "$(POLISH_OUT)"

# The 1.1 proof sheets: the pill normal and locked into handoff/pill-v7, the live text panel
# above the pill into handoff/live-text-v1.
proofs-1.1:
	swift build -c release --product RenderScreens
	.build/release/RenderScreens pillv7 handoff/pill-v7
	.build/release/RenderScreens livetext handoff/live-text-v1

# Motion videos of the previous pill from a spoken sample, with the build-11 and the build-01
# meter (needs ffmpeg). For the current pill: RenderScreens pillv6 <folder>.
motion:
	swift build -c release --product RenderScreens
	.build/release/RenderScreens motion "$(RENDER_OUT)"

# Release archive for GitHub: dist/$(APP_NAME)-$(VERSION).zip plus its .sha256, built fresh
# (builds/ is not touched). Signed with RELEASE_SIGN_NAME, never ad hoc: macOS keys the users'
# Microphone and Accessibility grants to the signature's designated requirement, and every
# release must keep the same one or each update asks for both permissions again.
# The zip is made with ditto, which keeps the signature intact.
RELEASE_SIGN_NAME ?= $(SIGN_NAME)
DIST_STAGE := .build/dist-staging
DIST_ZIP   := dist/$(APP_NAME)-$(VERSION).zip

dist:
	@if [ -e "$(DIST_ZIP)" ]; then echo "$(DIST_ZIP) already exists; raise VERSION in the Makefile for a new release."; exit 1; fi
	@if ! security find-identity -p codesigning | grep -q "\"$(RELEASE_SIGN_NAME)\""; then \
		echo "Signing identity \"$(RELEASE_SIGN_NAME)\" not found; releases are never signed ad hoc."; exit 1; \
	fi
	$(call assemble,$(DIST_STAGE),$(VERSION))
	codesign $(SIGN_FLAGS) --sign "$(RELEASE_SIGN_NAME)" "$(DIST_STAGE)/$(APP_NAME).app"
	codesign --verify --strict "$(DIST_STAGE)/$(APP_NAME).app"
	mkdir -p dist
	@# Without extended attributes: macOS stamps every file with com.apple.provenance, which ditto
	@# would zip as AppleDouble "._" files. Command line unzip leaves those inside the bundle. The
	@# signature lives in files, not in attributes, so the unpacked app still verifies (checked).
	ditto -c -k --norsrc --noextattr --keepParent "$(DIST_STAGE)/$(APP_NAME).app" "$(DIST_ZIP)"
	cd dist && shasum -a 256 "$(notdir $(DIST_ZIP))" > "$(notdir $(DIST_ZIP)).sha256"
	@codesign -dr - "$(DIST_STAGE)/$(APP_NAME).app" 2>&1 | grep designated
	@echo "Built $(DIST_ZIP)"; cat "$(DIST_ZIP).sha256"

clean:
	rm -rf .build/release .build/debug "$(TMP)" "$(DIST_STAGE)"
