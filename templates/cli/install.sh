#!/bin/sh
# installs starter for the current user, no root needed. three ways to run it:
#   curl -fsSL https://raw.githubusercontent.com/codywilliamson/starter/main/install.sh | sh
#   curl -fsSL https://raw.githubusercontent.com/codywilliamson/starter/main/install.sh | sh -s -- --version 1.2.3 --force
#   sh install.sh --uninstall
# options: --version 1.2.3, --install-dir <dir>, --force (reinstall), --no-path (no symlink), --uninstall, --help
# env fallbacks, an option wins: STARTER_VERSION, STARTER_INSTALL_DIR, STARTER_FORCE=1, STARTER_NO_PATH=1
# GITHUB_TOKEN, when set, is sent to api.github.com only (raises the rate limit), never to a download host
# posix sh only: it has to run under dash and macOS /bin/sh. no `local`, no [[ ]], no arrays
set -u

REPO="codywilliamson/starter"
RELEASES_PAGE="https://github.com/$REPO/releases"
EXE_NAME="starter"
VERSION_PATTERN='^v?[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$'
MAX_JSON_BYTES=1048576
MAX_ARCHIVE_BYTES=67108864
MAX_CHECKSUM_BYTES=4096
MAX_EXTRACTED_BYTES=268435456
USAGE_HINT="try: install.sh --version 1.2.3 --install-dir <dir> --force --no-path --uninstall"

# run state
VERB="install"
WORK=""
STAGE=""
CREATED_DIR=0
CUR_STEP=""
STEP_START=0
STEP_DETAIL=""
STEP_SKIP=""
STEP_NOTES=""
PROTO="=https"
OVERRIDE=0
HTTP_CODE=""
STRANDED=""
SWAP_OPEN=0
EFFECTIVE_URL=""
NL="
"
SAME=0
OUTCOME="installed"
REPORTED=""
EXE_OUT=""
EXE_ERR=""
LINKED=0
RUN_START=0

# ---- output: pretty on a terminal, plain for CI, redirects and agents ----

ESC=$(printf '\033')

flag_on() {
    _flag=$(printf '%s' "${1:-}" | tr -d ' \t')
    case "$_flag" in
        '' | 0 | [Ff][Aa][Ll][Ss][Ee] | [Nn][Oo] | [Oo][Ff][Ff]) return 1 ;;
    esac
    return 0
}

utf8_locale() {
    case "${LC_ALL:-${LC_CTYPE:-${LANG:-}}}" in
        *[Uu][Tt][Ff]-8* | *[Uu][Tt][Ff]8*) return 0 ;;
    esac
    return 1
}

MODE="pretty"
if [ -n "${CLAUDECODE:-}" ] || [ -n "${CODEX_SANDBOX:-}" ] || [ -n "${CODEX_SANDBOX_NETWORK_DISABLED:-}" ]; then
    MODE="agent"
elif [ -n "${CI:-}" ] || [ ! -t 1 ] || [ ! -t 2 ] || [ "${TERM:-dumb}" = "dumb" ]; then
    MODE="plain"
fi
PRETTY=0
COLOR=0
GLYPH_OK="ok"
GLYPH_FAIL="x"
if [ "$MODE" = "pretty" ]; then
    PRETTY=1
    [ -n "${NO_COLOR:-}" ] || COLOR=1
    if utf8_locale; then
        # U+2713 and U+2717, spelled as octal so this file stays ascii
        GLYPH_OK=$(printf '\342\234\223')
        GLYPH_FAIL=$(printf '\342\234\227')
    fi
fi

# control characters (ESC included) become spaces, so user text can never inject escapes
clean() {
    printf '%s' "$1" | tr '\000-\037\177' ' ' | tr -s ' ' | sed 's/^ //; s/ $//'
}

sty() {
    if [ "$COLOR" = 1 ]; then
        printf '%s[%sm%s%s[0m' "$ESC" "$1" "$2" "$ESC"
    else
        printf '%s' "$2"
    fi
}

say() { printf '%s\n' "$1"; }

err() { printf '%s\n' "$1" >&2; }

CLOCK_FINE=0
case "$(date +%s%N 2>/dev/null)" in
    '' | *[!0-9]*) ;;
    *) CLOCK_FINE=1 ;;
esac

now_ms() {
    if [ "$CLOCK_FINE" = 1 ]; then
        _ns=$(date +%s%N)
        echo $((_ns / 1000000))
    else
        # no sub-second clock here (macOS date has no %N): whole seconds
        echo $(($(date +%s) * 1000))
    fi
}

fmt_duration() {
    _ms=$1
    if [ "$CLOCK_FINE" = 0 ]; then
        if [ "$_ms" -lt 60000 ]; then
            printf '%ss' $((_ms / 1000))
        else
            printf '%sm%02ds' $((_ms / 60000)) $((_ms % 60000 / 1000))
        fi
    elif [ "$_ms" -lt 1000 ]; then
        printf '%sms' "$_ms"
    elif [ "$_ms" -lt 60000 ]; then
        printf '%s.%ss' $((_ms / 1000)) $((_ms % 1000 / 100))
    else
        printf '%sm%02ds' $((_ms / 60000)) $((_ms % 60000 / 1000))
    fi
}

fmt_size() {
    _b=$1
    if [ "$_b" -lt 1024 ]; then
        printf '%s B' "$_b"
    elif [ "$_b" -lt 1048576 ]; then
        printf '%s.%s KB' $((_b / 1024)) $((_b % 1024 * 10 / 1024))
    else
        printf '%s.%s MB' $((_b / 1048576)) $((_b % 1048576 * 10 / 1048576))
    fi
}

file_size() { wc -c <"$1" | tr -d ' '; }

title_begin() {
    if [ "$PRETTY" = 1 ]; then say "$(sty 1 "$(clean "$1")")"; else say "$(clean "$1")"; fi
}

title_fact() {
    _label=$(printf '%-12s' "$1")
    if [ "$PRETTY" = 1 ]; then
        say "  $(sty 2 "$_label") $(clean "$2")"
    else
        say "  $_label $(clean "$2")"
    fi
}

title_end() {
    if [ "$PRETTY" = 1 ]; then say ' '; fi
}

pending_show() {
    if [ "$PRETTY" = 1 ]; then printf '%s' "$(sty 2 "> $1...")"; fi
}

pending_clear() {
    if [ "$PRETTY" = 1 ]; then printf '\r%s[2K' "$ESC"; fi
}

add_note() {
    STEP_NOTES="$STEP_NOTES$1
"
}

notes_print() {
    [ -n "$STEP_NOTES" ] || return 0
    printf '%s' "$STEP_NOTES" | while IFS= read -r _note; do
        [ -n "$_note" ] || continue
        if [ "$PRETTY" = 1 ]; then say "    $(sty 2 "$(clean "$_note")")"; else say "     $(clean "$_note")"; fi
    done
}

# state is ok, skip or fail
step_line() {
    _time=$(fmt_duration $(($(now_ms) - STEP_START)))
    _detail=""
    [ -z "$STEP_DETAIL" ] || _detail=$(clean "$STEP_DETAIL")
    if [ "$PRETTY" = 1 ]; then
        _label=$(printf '%-12s' "$CUR_STEP")
        case "$1" in
            skip) say "$(sty 2 "- $_label $(printf '%6s' '')  skipped: $(clean "$STEP_SKIP")")" ;;
            fail) say "$(sty 31 "$GLYPH_FAIL") $_label $(sty 2 "$(printf '%6s' "$_time")")" ;;
            *)
                _tail=""
                [ -z "$_detail" ] || _tail="  $(sty 2 "$_detail")"
                say "$(sty 32 "$GLYPH_OK") $_label $(sty 2 "$(printf '%6s' "$_time")")$_tail"
                ;;
        esac
    else
        case "$1" in
            skip) say "- $CUR_STEP (skipped: $(clean "$STEP_SKIP"))" ;;
            fail) say "FAILED $CUR_STEP ($_time)" ;;
            *)
                _tail=""
                [ -z "$_detail" ] || _tail="  $_detail"
                say "ok $CUR_STEP ($_time)$_tail"
                ;;
        esac
    fi
    notes_print
}

# runs a step in this shell (a named dispatch, so shellcheck sees every step as called), so it can set STEP_DETAIL, STEP_SKIP and call add_note and die
run_step() {
    CUR_STEP=$1
    STEP_DETAIL=""
    STEP_SKIP=""
    STEP_NOTES=""
    STEP_START=$(now_ms)
    pending_show "$1"
    case "$2" in
        step_resolve) step_resolve ;;
        step_download) step_download ;;
        step_verify) step_verify ;;
        step_install) step_install ;;
        step_path) step_path ;;
        step_check) step_check ;;
        step_remove) step_remove ;;
        step_unlink) step_unlink ;;
    esac
    pending_clear
    if [ -n "$STEP_SKIP" ]; then step_line skip; else step_line ok; fi
    CUR_STEP=""
}

finish() {
    _headline=$(clean "$1")
    shift
    _time=$(fmt_duration $(($(now_ms) - RUN_START)))
    if [ "$PRETTY" = 1 ]; then
        say ' '
        say "$(sty '32;1' "$GLYPH_OK $_headline") $(sty 2 "in $_time")"
    else
        say "done: $_headline ($_time)"
    fi
    for _hint in "$@"; do
        if [ "$PRETTY" = 1 ]; then say "  $(sty 2 "$(clean "$_hint")")"; else say "  $(clean "$_hint")"; fi
    done
}

# an expected failure: message, an optional hint and the exit code (2 is usage). prints it once, cleans up through the exit trap
die() {
    if [ -n "$CUR_STEP" ]; then
        pending_clear
        step_line fail
        CUR_STEP=""
    fi
    _text="$VERB: $(clean "$1")"
    if [ "$PRETTY" = 1 ]; then
        err "$(sty '31;1' "$GLYPH_FAIL $_text")"
        [ -z "${2:-}" ] || err "  $(sty 2 "$(clean "$2")")"
    else
        err "$_text"
        [ -z "${2:-}" ] || err "  $(clean "$2")"
    fi
    exit "${3:-1}"
}

# ---- versions: compared on the numeric core, so 1.10.0 > 1.9.0 and +build or -prerelease do not matter ----

# one line only: grep matches per line, so a second line must not rescue a bad first one
is_version() {
    case "$1" in *"$NL"*) return 1 ;; esac
    printf '%s\n' "$1" | grep -Eq "$VERSION_PATTERN"
}

ver_core() {
    _v=${1#v}
    _v=${_v%%+*}
    _v=${_v%%-*}
    printf '%s' "$_v"
}

# prints -1 when $1 is older than $2, 1 when newer, 0 when the numeric cores match
ver_cmp() {
    _a=$(ver_core "$1")
    _b=$(ver_core "$2")
    for _i in 1 2 3; do
        _x=$(printf '%s' "$_a" | cut -d. -f"$_i")
        _y=$(printf '%s' "$_b" | cut -d. -f"$_i")
        if [ "$_x" -lt "$_y" ]; then echo -1; return 0; fi
        if [ "$_x" -gt "$_y" ]; then echo 1; return 0; fi
    done
    echo 0
}

# equal once +build is dropped, a prerelease still counts
same_version() {
    _x=${1#v}
    _y=${2#v}
    [ "${_x%%+*}" = "${_y%%+*}" ]
}

# ---- files: renames, not overwrites ----

# the first word of `--version`, or nothing when the exe is missing or broken
exe_version() {
    [ -f "$1" ] || return 0
    exe_run "$1" || return 0
    _first=${EXE_OUT%% *}
    if is_version "$_first"; then printf '%s' "${_first#v}"; fi
}

# `timeout -k` exists on gnu and busybox, not on macOS. probed once
TIMEOUT_K=""
have_timeout_k() {
    if [ -z "$TIMEOUT_K" ]; then
        if command -v timeout >/dev/null 2>&1 && timeout -k 1 5 true >/dev/null 2>&1; then TIMEOUT_K=1; else TIMEOUT_K=0; fi
    fi
    [ "$TIMEOUT_K" = 1 ]
}

# runs `<exe> --version` into EXE_OUT. returns 1 and sets EXE_ERR when it cannot run, fails or hangs (15 seconds, then killed)
exe_run() {
    EXE_OUT=""
    EXE_ERR=""
    ensure_work
    _outfile="$WORK/exe.out"
    _errfile="$WORK/exe.err"
    _flag="$WORK/exe.timedout"
    rm -f "$_flag"
    _code=0
    if have_timeout_k; then
        timeout -k 2 15 "$1" --version </dev/null >"$_outfile" 2>"$_errfile" || _code=$?
        if [ "$_code" -eq 124 ] || [ "$_code" -eq 137 ]; then : >"$_flag"; fi
    else
        # no timeout here: run it in the background with a watcher that kills it after 15 seconds
        "$1" --version </dev/null >"$_outfile" 2>"$_errfile" &
        _pid=$!
        (
            _i=0
            while [ "$_i" -lt 15 ]; do sleep 1; _i=$((_i + 1)); done
            : >"$_flag"
            kill "$_pid" 2>/dev/null
            sleep 2
            kill -9 "$_pid" 2>/dev/null
        ) >/dev/null 2>&1 </dev/null &
        _watch=$!
        { wait "$_pid"; } 2>/dev/null || _code=$?
        kill "$_watch" 2>/dev/null
        { wait "$_watch"; } 2>/dev/null
    fi
    if [ "$_code" -ne 0 ]; then
        EXE_ERR="it exited with code $_code"
        [ ! -f "$_flag" ] || EXE_ERR="it did not answer within 15 seconds"
        _more=$(head -c 200 "$_errfile" 2>/dev/null | tr '\n' ' ')
        [ -z "$_more" ] || EXE_ERR="$EXE_ERR: $_more"
        return 1
    fi
    EXE_OUT=$(head -n 1 "$_outfile")
    return 0
}

ensure_work() {
    [ -z "$WORK" ] || return 0
    WORK=$(mktemp -d "${TMPDIR:-/tmp}/starter-install.XXXXXX") || die "could not create a temp folder" "try: check that ${TMPDIR:-/tmp} is writable"
}

# shellcheck disable=SC2329 # runs from the exit trap, which shellcheck does not follow
cleanup() {
    # an interrupt mid-swap puts the old files back before the record of what moved is deleted
    if [ "$SWAP_OPEN" = 1 ] && [ -f "$SWAPPED" ]; then swap_undo; fi
    [ -z "$WORK" ] || rm -rf "${WORK:?}"
    [ -z "$STAGE" ] || rm -rf "${STAGE:?}"
    # only an install dir this run created and left empty
    if [ "$CREATED_DIR" = 1 ]; then rmdir "$INSTALL_DIR" 2>/dev/null; fi
    return 0
}

# a half-finished earlier run: put a stranded .old back when nothing else is there, drop stale stage folders
sweep_leftovers() {
    [ -d "$INSTALL_DIR" ] || return 0
    _old="$INSTALL_DIR/$EXE_NAME.old"
    if [ -e "$_old" ] || [ -L "$_old" ]; then
        if [ ! -e "$INSTALL_DIR/$EXE_NAME" ] && [ ! -L "$INSTALL_DIR/$EXE_NAME" ]; then
            mv "$_old" "$INSTALL_DIR/$EXE_NAME" 2>/dev/null
        else
            rm -rf "${_old:?}"
        fi
    fi
    for _stale in "$INSTALL_DIR"/.starter-install-*; do
        [ -e "$_stale" ] || continue
        rm -rf "${_stale:?}"
    done
    return 0
}

# moves every file in $STAGE into $INSTALL_DIR, each replaced file kept as <name>.old until swap_commit.
# SWAPPED gets one line per file, "1 name" when an old copy was set aside and "0 name" when there was none.
# on failure it puts everything back itself and returns 1 (STRANDED names what it could not restore)
swap_in() {
    SWAPPED="$WORK/swapped"
    : >"$SWAPPED"
    SWAP_OPEN=1
    _ok=1
    for _f in "$STAGE"/*; do
        _n=$(basename "$_f")
        _aside=0
        if [ -e "$INSTALL_DIR/$_n" ] || [ -L "$INSTALL_DIR/$_n" ]; then
            rm -rf "${INSTALL_DIR:?}/${_n:?}.old"
            mv "$INSTALL_DIR/$_n" "$INSTALL_DIR/$_n.old" || { _ok=0; break; }
            _aside=1
        fi
        # recorded only once the old copy is aside, so an undo never deletes an original that never moved
        printf '%s %s\n' "$_aside" "$_n" >>"$SWAPPED"
        mv "$_f" "$INSTALL_DIR/$_n" || { _ok=0; break; }
    done
    [ "$_ok" -eq 1 ] && return 0
    swap_undo
    SWAP_OPEN=0
    return 1
}

# puts the old files back (or removes the new ones when there was no old). only names swapped by this run are touched,
# so a stale .old of something else is never moved. sets STRANDED to what it could not restore
swap_undo() {
    STRANDED=""
    while read -r _aside _n; do
        if [ "$_aside" = 1 ] && { [ -e "$INSTALL_DIR/$_n.old" ] || [ -L "$INSTALL_DIR/$_n.old" ]; }; then
            rm -rf "${INSTALL_DIR:?}/${_n:?}"
            mv "$INSTALL_DIR/$_n.old" "$INSTALL_DIR/$_n" || STRANDED="$STRANDED $INSTALL_DIR/$_n.old"
        elif [ "$_aside" != 1 ]; then
            rm -rf "${INSTALL_DIR:?}/${_n:?}"
        fi
    done <"$SWAPPED"
    return 0
}

swap_commit() {
    while read -r _aside _n; do
        rm -rf "${INSTALL_DIR:?}/${_n:?}.old"
    done <"$SWAPPED"
    SWAP_OPEN=0
}

# ---- network ----

# loopback http only. the whole authority must be 127.x.y.z, localhost or [::1] with an optional port, so user info
# (http://127.0.0.1:80@evil.example/) and anything else odd fails
is_loopback_url() {
    case "$1" in
        *"$NL"*) return 1 ;;
        http://*) ;;
        *) return 1 ;;
    esac
    _rest=${1#http://}
    _hostport=${_rest%%/*}
    printf '%s\n' "$_hostport" | grep -Eq '^(127(\.[0-9]{1,3}){3}|localhost|\[::1\])(:[0-9]{1,5})?$'
}

download_url_ok() {
    if [ "$OVERRIDE" = 1 ]; then
        is_loopback_url "$1"
    else
        case "$1" in
            "https://github.com/$REPO/releases/download/"*) return 0 ;;
        esac
        return 1
    fi
}

# GET $1 into $2, at most $3 bytes. $4 is a bearer token for the api host, empty for downloads.
# sets HTTP_CODE and EFFECTIVE_URL. returns curl's exit code (99 when an override server redirected off loopback).
# the token goes through a config on stdin, so it never shows in a process list
http_get() {
    _cfg=""
    case "$1" in
        https://api.github.com/*) _cfg='header = "Accept: application/vnd.github+json"' ;;
    esac
    if [ -n "${4:-}" ]; then
        _tok=$(printf '%s' "$4" | sed 's/\\/\\\\/g; s/"/\\"/g')
        _cfg="$_cfg
header = \"Authorization: Bearer $_tok\""
    fi
    _out=$(printf '%s\n' "$_cfg" | curl -K - --proto "$PROTO" --proto-redir "$PROTO" --tlsv1.2 -sL --max-redirs 5 \
        --connect-timeout 20 --max-time 600 --max-filesize "$3" -A starter-install \
        -o "$2" -w '%{http_code} %{url_effective}' "$1")
    _rc=$?
    HTTP_CODE=${_out%% *}
    EFFECTIVE_URL=${_out#* }
    if [ "$_rc" -eq 0 ] && [ -f "$2" ] && [ "$(file_size "$2")" -gt "$3" ]; then _rc=63; fi
    # the test seam stays on loopback even through redirects
    if [ "$_rc" -eq 0 ] && [ "$OVERRIDE" = 1 ] && ! is_loopback_url "$EFFECTIVE_URL"; then _rc=99; fi
    return "$_rc"
}

curl_reason() {
    case "$1" in
        6) echo "could not resolve the host" ;;
        7) echo "could not connect" ;;
        28) echo "the request timed out" ;;
        63) echo "the download is larger than the allowed size" ;;
        99) echo "the server redirected away from loopback" ;;
        35 | 51 | 58 | 59 | 60 | 77 | 80 | 82 | 83 | 90 | 91) echo "the secure connection failed" ;;
        *) echo "the request failed (curl exit $1)" ;;
    esac
}

# ---- arguments ----

# an option's value is the next argument, or what follows = in --name=value
OPT_VERSION=""
OPT_DIR=""
OPT_FORCE=""
OPT_NO_PATH=""
UNINSTALL=0
WANT_HELP=0
BAD_ARG=""
BAD_MSG=""

parse_args() {
    while [ $# -gt 0 ]; do
        case "$1" in
            --force) OPT_FORCE=1 ;;
            --no-path) OPT_NO_PATH=1 ;;
            --uninstall) UNINSTALL=1; VERB="uninstall" ;;
            -h | --help) WANT_HELP=1 ;;
            --version | --install-dir)
                if [ $# -lt 2 ]; then BAD_ARG=1; BAD_MSG="$1 needs a value"; return 0; fi
                if [ "$1" = "--version" ]; then OPT_VERSION=$2; else OPT_DIR=$2; fi
                shift
                ;;
            --version=*) OPT_VERSION=${1#--version=} ;;
            --install-dir=*) OPT_DIR=${1#--install-dir=} ;;
            *) BAD_ARG=1; BAD_MSG="unknown argument '$1'"; return 0 ;;
        esac
        shift
    done
    return 0
}

print_help() {
    cat <<'EOF'
install starter for the current user, no root needed

usage: install.sh [options]

  --version 1.2.3      install this release instead of the latest
  --install-dir <dir>  install here instead of ~/.local/share/starter
  --force              reinstall even when that version is already there
  --no-path            do not link starter into ~/.local/bin
  --uninstall          remove starter
  -h, --help           show this

environment (an option wins): STARTER_VERSION, STARTER_INSTALL_DIR, STARTER_FORCE=1, STARTER_NO_PATH=1
GITHUB_TOKEN raises GitHub's rate limit and is sent to api.github.com only

through a pipe: curl -fsSL <url>/install.sh | sh -s -- --version 1.2.3
EOF
}

abs_dir() {
    _tilde='~'
    case "$1" in
        "$_tilde") _d=$HOME ;;
        "$_tilde"/*) _d="$HOME/${1#"$_tilde"/}" ;;
        /*) _d=$1 ;;
        *) _d="$PWD/$1" ;;
    esac
    while [ "${#_d}" -gt 1 ] && [ "${_d%/}" != "$_d" ]; do _d=${_d%/}; done
    printf '%s' "$_d"
}

# $1 on PATH?
on_path() {
    case ":$PATH:" in
        *":$1:"*) return 0 ;;
    esac
    return 1
}

# a command as it is typed: quoted only when it has characters the shell would treat specially
shell_word() {
    case "$1" in
        *[!A-Za-z0-9_./+~-]*)
            _q=$(printf '%s' "$1" | sed "s/'/'\\\\''/g")
            printf "'%s'" "$_q"
            ;;
        *) printf '%s' "$1" ;;
    esac
}

# ---- the steps ----

step_resolve() {
    command -v curl >/dev/null 2>&1 || die "curl is required but was not found" "try: install curl and run this again"
    command -v tar >/dev/null 2>&1 || die "tar is required but was not found" "try: install tar and run this again"
    _system="$(uname -s)-$(uname -m)"
    case "$_system" in
        Linux-x86_64) RID="linux-x64" ;;
        Darwin-arm64) RID="osx-arm64" ;;
        Darwin-x86_64)
            # a shell running under Rosetta reports x86_64 on an arm64 machine
            if [ "$(sysctl -n hw.optional.arm64 2>/dev/null)" = 1 ]; then RID="osx-arm64"; else die "$EXE_NAME ships linux-x64 and osx-arm64 builds and this machine is $_system" "try: see the builds at $RELEASES_PAGE"; fi
            ;;
        MINGW* | MSYS* | CYGWIN*) die "install.sh is for Linux and macOS" "try: irm https://raw.githubusercontent.com/$REPO/main/install.ps1 | iex" ;;
        *) die "$EXE_NAME ships linux-x64 and osx-arm64 builds and this machine is $_system" "try: see the builds at $RELEASES_PAGE" ;;
    esac

    ensure_work
    _token=""
    # the token goes to the api host only, never to a download. a value with control characters cannot be written into a
    # curl config, so it is skipped with a note instead of silently
    case "$RELEASE_URL" in
        https://api.github.com/*)
            if [ -n "${GITHUB_TOKEN:-}" ]; then
                if [ "$(printf '%s' "$GITHUB_TOKEN" | tr -d '\000-\037\177')" = "$GITHUB_TOKEN" ]; then
                    _token=$GITHUB_TOKEN
                else
                    add_note "GITHUB_TOKEN has control characters, so it was not sent"
                fi
            fi
            ;;
    esac
    _rc=0
    http_get "$RELEASE_URL" "$WORK/release.json" "$MAX_JSON_BYTES" "$_token" || _rc=$?
    # a stale or revoked token is a 401 where no token would have worked: retry once without it
    if [ "$_rc" -eq 0 ] && [ "$HTTP_CODE" = 401 ] && [ -n "$_token" ]; then
        add_note "GitHub rejected GITHUB_TOKEN (HTTP 401), so it was ignored. unset it or replace it"
        _token=""
        _rc=0
        http_get "$RELEASE_URL" "$WORK/release.json" "$MAX_JSON_BYTES" "" || _rc=$?
    fi
    if [ "$_rc" -ne 0 ]; then
        die "could not read the release: $(curl_reason "$_rc")" "try: check your connection and run this again, or see $RELEASES_PAGE"
    fi
    case "$HTTP_CODE" in
        200) ;;
        403 | 429) die "GitHub refused the request (HTTP $HTTP_CODE), most likely its rate limit of 60 unauthenticated requests an hour per IP" "try: wait a few minutes and run this again, or set a valid GITHUB_TOKEN" ;;
        404)
            if [ -n "$WANT_VERSION" ]; then _what="there is no release v$WANT_VERSION"; else _what="there is no release yet"; fi
            die "$_what" "try: see the versions at $RELEASES_PAGE"
            ;;
        *) die "could not read the release: the server answered HTTP $HTTP_CODE" "try: check your connection and run this again, or see $RELEASES_PAGE" ;;
    esac

    # one json key per line, whatever the layout, so a plain sed can read it without jq
    sed 's/[,{}]/\
/g' "$WORK/release.json" >"$WORK/release.lines"
    _tag=$(sed -n 's/.*"tag_name"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' "$WORK/release.lines" | head -n 1)
    if ! is_version "$_tag"; then die "the release has no usable tag" "try: see $RELEASES_PAGE"; fi
    VERSION=${_tag#v}
    ARCHIVE="$EXE_NAME-$VERSION-$RID.tar.gz"
    ARCHIVE_URL=""
    SUM_URL=""
    sed -n 's/.*"browser_download_url"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' "$WORK/release.lines" >"$WORK/release.urls"
    while IFS= read -r _url; do
        case "$_url" in
            */"$ARCHIVE") ARCHIVE_URL=$_url ;;
            */"$ARCHIVE.sha256") SUM_URL=$_url ;;
        esac
    done <"$WORK/release.urls"
    if [ -z "$ARCHIVE_URL" ] || [ -z "$SUM_URL" ]; then
        die "release v$VERSION has no $ARCHIVE and $ARCHIVE.sha256" "try: see $RELEASES_PAGE"
    fi
    for _url in "$ARCHIVE_URL" "$SUM_URL"; do
        download_url_ok "$_url" || die "unexpected download url $_url" "try: see $RELEASES_PAGE"
    done
    if [ -n "$INSTALLED" ] && same_version "$INSTALLED" "$VERSION" && [ "$FORCE" != 1 ]; then SAME=1; fi
    STEP_DETAIL="$EXE_NAME $VERSION"
}

step_download() {
    if [ "$SAME" = 1 ]; then STEP_SKIP="already installed"; return 0; fi
    ZIP="$WORK/$ARCHIVE"
    SUMFILE="$ZIP.sha256"
    _rc=0
    # no token here: these hosts are not the api
    http_get "$ARCHIVE_URL" "$ZIP" "$MAX_ARCHIVE_BYTES" "" || _rc=$?
    if [ "$_rc" -ne 0 ]; then die "download failed: $(curl_reason "$_rc")" "try: run this again, or download by hand from $RELEASES_PAGE"; fi
    [ "$HTTP_CODE" = 200 ] || die "download failed: the server answered HTTP $HTTP_CODE" "try: run this again, or download by hand from $RELEASES_PAGE"
    http_get "$SUM_URL" "$SUMFILE" "$MAX_CHECKSUM_BYTES" "" || _rc=$?
    if [ "$_rc" -ne 0 ]; then die "download failed: $(curl_reason "$_rc")" "try: run this again, or download by hand from $RELEASES_PAGE"; fi
    [ "$HTTP_CODE" = 200 ] || die "download failed: the server answered HTTP $HTTP_CODE" "try: run this again, or download by hand from $RELEASES_PAGE"
    STEP_DETAIL="$ARCHIVE, $(fmt_size "$(file_size "$ZIP")")"
}

step_verify() {
    if [ "$SAME" = 1 ]; then STEP_SKIP="already installed"; return 0; fi
    _expected=$(awk '{print tolower($1); exit}' "$SUMFILE")
    case "$_expected" in
        *[!0-9a-f]* | "") die "the .sha256 file is malformed, nothing was installed" "try: see $RELEASES_PAGE" ;;
    esac
    [ "${#_expected}" -eq 64 ] || die "the .sha256 file is malformed, nothing was installed" "try: see $RELEASES_PAGE"
    if command -v sha256sum >/dev/null 2>&1; then
        _actual=$(sha256sum "$ZIP" | awk '{print $1}')
    elif command -v shasum >/dev/null 2>&1; then
        _actual=$(shasum -a 256 "$ZIP" | awk '{print $1}')
    else
        die "neither sha256sum nor shasum was found, nothing was installed" "try: install coreutils (sha256sum) and run this again"
    fi
    [ "$_actual" = "$_expected" ] || die "sha256 mismatch (expected $_expected, got $_actual), nothing was installed" "try: run this again, or see $RELEASES_PAGE"
    STEP_DETAIL="sha256 ok"
}

# unpacks into $WORK/x and sets PAYLOAD to the folder that holds the exe
unpack_archive() {
    _x="$WORK/x"
    mkdir "$_x"
    # a gzip bomb is read only up to the cap, and entries that climb out of the folder are refused before anything is written
    _size=$(gzip -dc "$ZIP" 2>/dev/null | head -c $((MAX_EXTRACTED_BYTES + 1)) | wc -c | tr -d ' ')
    [ "$_size" -le "$MAX_EXTRACTED_BYTES" ] || die "the archive unpacks to more than $((MAX_EXTRACTED_BYTES / 1048576)) MB, nothing was installed" "try: see $RELEASES_PAGE"
    tar -tvzf "$ZIP" </dev/null >"$WORK/listing" 2>/dev/null || die "the archive could not be read, nothing was installed" "try: run this again, or see $RELEASES_PAGE"
    # only plain files and folders: a link entry could point a later file outside the folder
    if grep -q '^[^-d]' "$WORK/listing"; then die "the archive has links or special files, nothing was installed" "try: see $RELEASES_PAGE"; fi
    tar -tzf "$ZIP" </dev/null >"$WORK/entries" 2>/dev/null || die "the archive could not be read, nothing was installed" "try: run this again, or see $RELEASES_PAGE"
    if grep -Eq '(^/|(^|/)\.\.(/|$))' "$WORK/entries"; then die "the archive has unsafe paths, nothing was installed" "try: see $RELEASES_PAGE"; fi
    tar -xzf "$ZIP" -C "$_x" </dev/null 2>/dev/null || die "the archive could not be unpacked, nothing was installed" "try: run this again, or see $RELEASES_PAGE"
    PAYLOAD=$_x
    if [ ! -f "$_x/$EXE_NAME" ]; then
        for _d in "$_x"/*; do
            if [ -d "$_d" ] && [ ! -L "$_d" ]; then PAYLOAD=$_d; break; fi
        done
    fi
    if [ ! -f "$PAYLOAD/$EXE_NAME" ] || [ -L "$PAYLOAD/$EXE_NAME" ]; then
        die "the archive has no $EXE_NAME binary, nothing was installed" "try: see $RELEASES_PAGE"
    fi
}

step_install() {
    if [ "$SAME" = 1 ]; then
        STEP_DETAIL="already installed, $EXE_NAME $VERSION"
        OUTCOME="unchanged"
        return 0
    fi
    unpack_archive

    if [ ! -d "$INSTALL_DIR" ]; then
        mkdir -p "$INSTALL_DIR" 2>/dev/null || die "could not create $INSTALL_DIR" "try: install.sh --install-dir <a folder you can write to>"
        CREATED_DIR=1
    fi
    # stage inside the target so the final moves are same-volume renames
    STAGE="$INSTALL_DIR/.starter-install-$$"
    mkdir "$STAGE" 2>/dev/null || die "could not write to $INSTALL_DIR" "try: install.sh --install-dir <a folder you can write to>"
    for _f in "$PAYLOAD"/*; do
        if [ -f "$_f" ] && [ ! -L "$_f" ]; then
            cp "$_f" "$STAGE"/ || die "could not copy into $INSTALL_DIR" "try: check the free space and run this again"
        fi
    done
    chmod +x "$STAGE/$EXE_NAME"

    if ! swap_in; then
        _outcome="the old files were restored"
        [ -z "$STRANDED" ] || _outcome="could not put back:$STRANDED"
        die "could not replace the files, $_outcome" "try: close any running $EXE_NAME and run this again"
    fi
    rm -rf "${STAGE:?}"
    STAGE=""
    # run the new exe before anything else is touched: a build that cannot start must not cost the user a working one
    if exe_run "$EXE"; then
        REPORTED=$EXE_OUT
    else
        _why=$EXE_ERR
        _had_old=0
        while read -r _aside _n; do
            if [ "$_aside" = 1 ]; then _had_old=1; fi
        done <"$SWAPPED"
        swap_undo
        SWAP_OPEN=0
        if [ -n "$STRANDED" ]; then
            _outcome="could not put back:$STRANDED"
        elif [ "$_had_old" = 1 ]; then
            _outcome="the old one was restored"
        else
            _outcome="nothing was installed"
        fi
        die "the new exe did not run, $_outcome ($_why)" "try: run this again, or see $RELEASES_PAGE"
    fi
    swap_commit
    CREATED_DIR=0
    if [ -n "$INSTALLED" ] && same_version "$INSTALLED" "$VERSION"; then
        OUTCOME="reinstalled"
        STEP_DETAIL="reinstalled $VERSION"
    elif [ -n "$INSTALLED" ]; then
        OUTCOME="updated"
        [ "$(ver_cmp "$VERSION" "$INSTALLED")" -ge 0 ] || OUTCOME="downgraded"
        STEP_DETAIL="$INSTALLED -> $VERSION"
    else
        OUTCOME="installed"
        STEP_DETAIL="$EXE_NAME $VERSION"
    fi
}

# the default install gets a symlink in ~/.local/bin. a custom dir is left as it is and only checked against PATH.
# rc files are never edited: when the folder is not on PATH the step prints the line to add
step_path() {
    if [ "$NO_PATH" = 1 ]; then STEP_SKIP="--no-path"; return 0; fi
    if [ "$DEFAULT_DIR" = 1 ]; then
        BIN_DIR="$HOME/.local/bin"
        LINK="$BIN_DIR/$EXE_NAME"
        if [ -L "$LINK" ] && [ "$(readlink "$LINK")" = "$EXE" ]; then
            STEP_DETAIL="already linked $LINK"
        elif [ -d "$LINK" ] && [ ! -L "$LINK" ]; then
            STEP_SKIP="$LINK is a folder, left alone"
            return 0
        elif { [ -e "$LINK" ] || [ -L "$LINK" ]; } && [ "$FORCE" != 1 ]; then
            STEP_SKIP="$LINK exists and is not a link to this install, left alone (--force replaces it)"
            return 0
        else
            # the install worked, so a link that cannot be made is a warning and the PATH line for the real folder
            if mkdir -p "$BIN_DIR" 2>/dev/null && rm -f "$LINK" && ln -s "$EXE" "$LINK" 2>/dev/null; then
                STEP_DETAIL="linked $LINK"
            else
                STEP_DETAIL="could not link $LINK"
                add_note "$EXE_NAME is installed but $LINK could not be made, so use the folder it is in"
                BIN_DIR=$INSTALL_DIR
            fi
        fi
    else
        BIN_DIR=$INSTALL_DIR
        if on_path "$BIN_DIR"; then STEP_DETAIL="already on your PATH"; else STEP_DETAIL="$BIN_DIR is not on your PATH"; fi
    fi
    # `starter` typed in a new shell finds it only when the folder holding it is on PATH
    if on_path "$BIN_DIR"; then
        LINKED=1
    else
        add_note "add it to your PATH: export PATH=\"$BIN_DIR:\$PATH\"  (put that in your shell rc file)"
    fi
}

step_check() {
    _reported=$REPORTED
    if [ -z "$_reported" ]; then
        exe_run "$EXE" || die "$EXE does not run: $EXE_ERR" "try: run this again with --force"
        _reported=$EXE_OUT
    fi
    STEP_DETAIL=$_reported
    if ! same_version "${_reported%% *}" "$VERSION"; then add_note "the release is v$VERSION but the exe reports $_reported"; fi
}

step_remove() {
    if [ ! -d "$INSTALL_DIR" ]; then STEP_SKIP="not installed"; return 0; fi
    _removed=0
    if [ -e "$EXE" ] || [ -L "$EXE" ]; then
        rm -rf "${EXE:?}" 2>/dev/null
        if [ -e "$EXE" ] || [ -L "$EXE" ]; then die "could not remove $EXE" "try: close any running $EXE_NAME and run this again"; fi
        _removed=1
    fi
    rm -rf "${INSTALL_DIR:?}/$EXE_NAME.old"
    for _stale in "$INSTALL_DIR"/.starter-install-*; do
        [ -e "$_stale" ] || continue
        rm -rf "${_stale:?}"
    done
    _folder="folder kept"
    if rmdir "$INSTALL_DIR" 2>/dev/null; then
        _folder="folder removed"
    elif [ "$_removed" -gt 0 ]; then
        add_note "$INSTALL_DIR has other files in it, so the folder was left"
    fi
    if [ "$_removed" -eq 0 ] && [ "$_folder" = "folder kept" ]; then STEP_SKIP="not installed"; return 0; fi
    STEP_DETAIL="$_removed file, $_folder"
    [ "$_removed" -eq 1 ] || STEP_DETAIL="$_removed files, $_folder"
    OUTCOME="uninstalled"
}

step_unlink() {
    if [ "$NO_PATH" = 1 ]; then STEP_SKIP="--no-path"; return 0; fi
    _bin="$HOME/.local/bin"
    _link="$_bin/$EXE_NAME"
    # only a link that points at this install, never somebody else's file
    if [ -L "$_link" ] && [ "$(readlink "$_link")" = "$EXE" ]; then
        rm -f "$_link"
        STEP_DETAIL="removed $_link"
    else
        STEP_DETAIL="no link to remove"
    fi
    if [ "$DEFAULT_DIR" = 1 ]; then _dir=$_bin; else _dir=$INSTALL_DIR; fi
    add_note "if you added $_dir to your PATH, remove that line from your shell rc file"
}

# ---- the run ----

main() {
    RUN_START=$(now_ms)
    parse_args "$@"
    if [ "$WANT_HELP" = 1 ] && [ -z "$BAD_ARG" ]; then print_help; exit 0; fi
    [ -z "$BAD_ARG" ] || die "$BAD_MSG" "$USAGE_HINT" 2

    WANT_VERSION=${OPT_VERSION:-${STARTER_VERSION:-}}
    if [ -n "$WANT_VERSION" ]; then
        WANT_VERSION=$(printf '%s' "$WANT_VERSION" | tr -d ' \t')
        is_version "$WANT_VERSION" || die "'$WANT_VERSION' is not a version" "try: install.sh --version 1.2.3" 2
        WANT_VERSION=${WANT_VERSION#v}
    fi
    FORCE=0
    if [ -n "$OPT_FORCE" ] || flag_on "${STARTER_FORCE:-}"; then FORCE=1; fi
    NO_PATH=0
    if [ -n "$OPT_NO_PATH" ] || flag_on "${STARTER_NO_PATH:-}"; then NO_PATH=1; fi

    [ -n "${HOME:-}" ] || die "HOME is not set" "try: set HOME, or pass --install-dir <dir>" 2
    DEFAULT_DIR=0
    _dir_text=${OPT_DIR:-${STARTER_INSTALL_DIR:-}}
    DEFAULT_INSTALL_DIR="$HOME/.local/share/$EXE_NAME"
    if [ -n "$_dir_text" ]; then INSTALL_DIR=$(abs_dir "$_dir_text"); else INSTALL_DIR=$DEFAULT_INSTALL_DIR; fi
    [ "$INSTALL_DIR" != "$DEFAULT_INSTALL_DIR" ] || DEFAULT_DIR=1
    if [ -f "$INSTALL_DIR" ]; then die "$INSTALL_DIR is a file, not a folder" "try: install.sh --install-dir <folder>" 2; fi
    EXE="$INSTALL_DIR/$EXE_NAME"

    API="https://api.github.com/repos/$REPO/releases"
    if [ -n "$WANT_VERSION" ]; then RELEASE_URL="$API/tags/v$WANT_VERSION"; else RELEASE_URL="$API/latest"; fi
    SOURCE="github.com/$REPO"
    if [ -n "${STARTER_RELEASES_URL:-}" ]; then
        is_loopback_url "$STARTER_RELEASES_URL" || die "STARTER_RELEASES_URL must be plain http to a loopback address" "try: remove STARTER_RELEASES_URL to install from GitHub" 2
        RELEASE_URL=$STARTER_RELEASES_URL
        OVERRIDE=1
        PROTO="=http"
        _rest=${RELEASE_URL#http://}
        SOURCE=${_rest%%/*}
    fi

    title_begin "$VERB $EXE_NAME"
    if [ "$UNINSTALL" = 1 ]; then
        title_fact target "$INSTALL_DIR"
        title_end
        run_step remove step_remove
        run_step path step_unlink
        if [ "$OUTCOME" = "uninstalled" ]; then
            finish "uninstalled $EXE_NAME"
            FOOTER="$EXE_NAME removed from $INSTALL_DIR"
        else
            finish "$EXE_NAME was not installed"
            FOOTER="$EXE_NAME not installed in $INSTALL_DIR"
        fi
    else
        title_fact version "${WANT_VERSION:-latest}"
        title_fact target "$INSTALL_DIR"
        title_fact source "$SOURCE"
        title_end
        ensure_work
        # a stranded .old is put back first, so the installed version is read from what is really there
        sweep_leftovers
        INSTALLED=$(exe_version "$EXE")
        run_step resolve step_resolve
        run_step download step_download
        run_step verify step_verify
        run_step install step_install
        run_step path step_path
        run_step check step_check
        case "$OUTCOME" in
            unchanged) _headline="already installed, $EXE_NAME $VERSION" ;;
            updated) _headline="updated $EXE_NAME $INSTALLED to $VERSION" ;;
            downgraded) _headline="downgraded $EXE_NAME $INSTALLED to $VERSION" ;;
            reinstalled) _headline="reinstalled $EXE_NAME $VERSION" ;;
            *) _headline="installed $EXE_NAME $VERSION" ;;
        esac
        # plain `starter` only when a new shell would find it, otherwise the full path
        if [ "$LINKED" = 1 ]; then _run=$EXE_NAME; else _run=$(shell_word "$EXE"); fi
        finish "$_headline" "try: $_run --help" "try: $_run update --check"
        FOOTER="$EXE_NAME $VERSION -> $INSTALL_DIR"
    fi
    if [ "$MODE" = "agent" ]; then
        err "$VERB: $(clean "$FOOTER"), $(fmt_duration $(($(now_ms) - RUN_START)))"
    fi
    exit 0
}

# the exit trap reads INSTALL_DIR even when an early usage error fires first
INSTALL_DIR=""
INSTALLED=""
SWAPPED=""
trap cleanup EXIT
trap 'exit 130' INT TERM HUP
main "$@"
