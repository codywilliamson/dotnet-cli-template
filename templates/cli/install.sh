#!/bin/sh
# installs starter for the current user, no root needed:
#   curl -fsSL https://raw.githubusercontent.com/codywilliamson/starter/main/install.sh | sh
# env: STARTER_INSTALL_DIR, STARTER_VERSION (e.g. 0.1.0), STARTER_FORCE=1 (reinstall)
set -eu

REPO="codywilliamson/starter"
RELEASES_PAGE="https://github.com/$REPO/releases"
RATE_NOTE="GitHub allows 60 unauthenticated API requests per hour per IP, so this may be a rate limit."

work=""
cleanup() {
    [ -z "$work" ] || rm -rf "${work:?}"
    return 0
}
trap cleanup EXIT
trap 'exit 130' INT TERM

fail() {
    echo "starter install: $*" >&2
    exit 1
}

fetch() {
    curl --proto '=https' --proto-redir '=https' --tlsv1.2 -fsSL "$@"
}

# moves everything in $1 into $2, keeping each replaced entry as <name>.old until all of them are in
swap_in() {
    stage="$1"
    dest="$2"
    swapped="$work/swapped"
    : > "$swapped"
    ok=1
    for f in "$stage"/*; do
        n="$(basename "$f")"
        if [ -e "$dest/$n" ] || [ -L "$dest/$n" ]; then
            rm -rf "${dest:?}/${n:?}.old"
            mv "$dest/$n" "$dest/$n.old" || { ok=0; break; }
        fi
        # recorded only once the old copy is aside, so rollback never deletes an original that never moved
        echo "$n" >> "$swapped"
        mv "$f" "$dest/$n" || { ok=0; break; }
    done
    if [ "$ok" -eq 1 ]; then
        while read -r n; do rm -rf "${dest:?}/${n:?}.old"; done < "$swapped"
        return 0
    fi
    while read -r n; do
        if [ -e "$dest/$n.old" ] || [ -L "$dest/$n.old" ]; then
            rm -rf "${dest:?}/${n:?}"
            mv "$dest/$n.old" "$dest/$n"
        else
            rm -rf "${dest:?}/${n:?}"
        fi
    done < "$swapped"
    return 1
}

main() {
    command -v curl >/dev/null 2>&1 || fail "curl is required but was not found"
    command -v tar >/dev/null 2>&1 || fail "tar is required but was not found"

    case "$(uname -s)-$(uname -m)" in
        Linux-x86_64) rid="linux-x64" ;;
        Darwin-arm64) rid="osx-arm64" ;;
        *) fail "no build for $(uname -s) $(uname -m). Supported: Linux x86_64 and macOS arm64. Releases: $RELEASES_PAGE" ;;
    esac

    link=""
    if [ -n "${STARTER_INSTALL_DIR:-}" ]; then
        install_dir="$STARTER_INSTALL_DIR"
    else
        install_dir="$HOME/.local/share/starter"
        link="$HOME/.local/bin/starter"
    fi

    if [ -e "$install_dir/starter" ] && [ -z "${STARTER_FORCE:-}" ]; then
        fail "starter is already installed at $install_dir. Run 'starter update' to upgrade, or set STARTER_FORCE=1 to reinstall."
    fi

    if [ -n "${STARTER_VERSION:-}" ]; then
        version="${STARTER_VERSION#v}"
    else
        echo "looking up the latest release"
        json="$(fetch -H 'Accept: application/vnd.github+json' "https://api.github.com/repos/$REPO/releases/latest")" ||
            fail "could not read the latest release (see the curl error above). $RATE_NOTE Releases: $RELEASES_PAGE"
        tag="$(printf '%s\n' "$json" | sed -n 's/.*"tag_name"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' | head -n 1)"
        [ -n "$tag" ] || fail "could not read the latest release tag. Releases: $RELEASES_PAGE"
        version="${tag#v}"
    fi

    name="starter-$version-$rid.tar.gz"
    base="https://github.com/$REPO/releases/download/v$version"

    work="$(mktemp -d)"

    echo "downloading $name"
    fetch -o "$work/$name" "$base/$name" || fail "could not download $base/$name (see the curl error above). Releases: $RELEASES_PAGE"
    fetch -o "$work/$name.sha256" "$base/$name.sha256" || fail "could not download the .sha256 file (see the curl error above)"

    expected="$(awk '{print tolower($1); exit}' "$work/$name.sha256")"
    case "$expected" in
        *[!0-9a-f]* | "") fail "the .sha256 file is malformed, nothing was installed" ;;
    esac
    [ "${#expected}" -eq 64 ] || fail "the .sha256 file is malformed, nothing was installed"
    if command -v sha256sum >/dev/null 2>&1; then
        actual="$(sha256sum "$work/$name" | awk '{print $1}')"
    else
        actual="$(shasum -a 256 "$work/$name" | awk '{print $1}')"
    fi
    [ "$actual" = "$expected" ] || fail "sha256 mismatch (expected $expected, got $actual), nothing was installed"
    echo "sha256 ok"

    mkdir "$work/x"
    tar -xzf "$work/$name" -C "$work/x"
    payload="$work/x/starter-$version-$rid"
    [ -f "$payload/starter" ] || fail "the archive has no starter binary, nothing was installed"

    # stage inside the target so the final moves are same-volume renames
    mkdir -p "$install_dir"
    stage="$install_dir/.starter-install-$$"
    mkdir "$stage"
    if ! cp -R "$payload"/. "$stage"/; then
        rm -rf "${stage:?}"
        fail "could not copy into $install_dir"
    fi
    chmod +x "$stage/starter"
    if ! swap_in "$stage" "$install_dir"; then
        rm -rf "${stage:?}"
        fail "install failed and the old files were restored"
    fi
    rm -rf "${stage:?}"
    echo "installed starter $version to $install_dir"

    bin_dir="$install_dir"
    if [ -n "$link" ]; then
        bin_dir="$(dirname "$link")"
        mkdir -p "$bin_dir"
        if [ -L "$link" ] && [ "$(readlink "$link")" = "$install_dir/starter" ]; then
            echo "$link already points here"
        elif { [ -e "$link" ] || [ -L "$link" ]; } && [ -z "${STARTER_FORCE:-}" ]; then
            echo "warning: $link already exists and is not a link to this install, so it was left alone (set STARTER_FORCE=1 to replace it). Run $install_dir/starter directly." >&2
        else
            ln -sf "$install_dir/starter" "$link"
            echo "linked $link"
        fi
    else
        echo "starter is at $install_dir/starter"
    fi
    case ":$PATH:" in
        *":$bin_dir:"*) ;;
        *) echo "add it to your PATH: export PATH=\"$bin_dir:\$PATH\"  (put that in your shell rc file)" ;;
    esac

    "$install_dir/starter" --version
    echo "next: starter --help, or starter update later to upgrade"
}

main
