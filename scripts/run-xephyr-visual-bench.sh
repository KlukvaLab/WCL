#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
sample="$repo_root/Wcl.PreviewHost/Samples/XephyrVisualBench.xaml"

display="${WCL_XEPHYR_DISPLAY:-:93}"
screen="${WCL_XEPHYR_SCREEN:-1440x1000}"
theme="${WCL_THEME:-light}"
layout_trace="${WCL_LAYOUT_TRACE:-0}"

parent_display="${WCL_PARENT_DISPLAY:-${DISPLAY:-:0}}"
parent_xauthority="${WCL_PARENT_XAUTHORITY:-${XAUTHORITY:-$HOME/.Xauthority}}"

for command_name in Xephyr xauth xdpyinfo dotnet; do
    if ! command -v "$command_name" >/dev/null 2>&1; then
        echo "Required command not found: $command_name" >&2
        exit 1
    fi
done

if [[ ! "$parent_display" =~ ^:[0-9]+$ ]]; then
    echo "WCL_PARENT_DISPLAY must use the form :0 (got '$parent_display')." >&2
    exit 1
fi

if [[ ! -r "$parent_xauthority" ]]; then
    echo "Parent Xauthority file is not readable: $parent_xauthority" >&2
    exit 1
fi

if ! DISPLAY="$parent_display" XAUTHORITY="$parent_xauthority" xdpyinfo >/dev/null 2>&1; then
    echo "Cannot connect to parent X display $parent_display using $parent_xauthority." >&2
    exit 1
fi

if [[ ! "$display" =~ ^:[0-9]+$ ]]; then
    echo "WCL_XEPHYR_DISPLAY must use the form :93 (got '$display')." >&2
    exit 1
fi

if [[ "$theme" != "light" && "$theme" != "dark" ]]; then
    echo "WCL_THEME must be either light or dark." >&2
    exit 1
fi

display_number="${display#:}"
socket_path="/tmp/.X11-unix/X${display_number}"
lock_path="/tmp/.X${display_number}-lock"
if [[ -S "$socket_path" || -e "$lock_path" ]]; then
    echo "X display $display is already in use. Set WCL_XEPHYR_DISPLAY to another display number." >&2
    exit 1
fi

state_home="${XDG_STATE_HOME:-$HOME/.local/state}"
log_dir="$state_home/wcl/xephyr-visual-bench"
mkdir -p "$log_dir"
xephyr_log="$log_dir/xephyr.log"

auth_file="$(mktemp "${TMPDIR:-/tmp}/wcl-xephyr-auth.XXXXXX")"
xephyr_pid=""
cleanup() {
    if [[ -n "$xephyr_pid" ]] && kill -0 "$xephyr_pid" 2>/dev/null; then
        kill -TERM "$xephyr_pid" 2>/dev/null || true
        wait "$xephyr_pid" 2>/dev/null || true
    fi
    rm -f "$auth_file"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

cookie="$(od -An -N16 -tx1 /dev/urandom | tr -d ' \n')"
xauth -f "$auth_file" add "$display" MIT-MAGIC-COOKIE-1 "$cookie"

DISPLAY="$parent_display" XAUTHORITY="$parent_xauthority" \
    Xephyr "$display" -auth "$auth_file" -screen "$screen" -resizeable -nolisten tcp -noreset \
    >"$xephyr_log" 2>&1 &
xephyr_pid=$!

ready=0
for _ in $(seq 1 60); do
    if DISPLAY="$display" XAUTHORITY="$auth_file" xdpyinfo >/dev/null 2>&1; then
        ready=1
        break
    fi

    if ! kill -0 "$xephyr_pid" 2>/dev/null; then
        break
    fi
    sleep 0.1
done

if [[ "$ready" != "1" ]]; then
    echo "Xephyr did not become ready. Its log is at: $xephyr_log" >&2
    cat "$xephyr_log" >&2 || true
    exit 1
fi

preview_args=(
    --xaml "$sample"
    --theme "$theme"
    --demo-data
)
if [[ "$layout_trace" == "1" ]]; then
    preview_args+=(--layout-trace)
fi

echo "Parent X display: $parent_display"
echo "Xephyr display: $display ($screen)"
echo "Theme: $theme"
echo "Xephyr log: $xephyr_log"
DISPLAY="$display" XAUTHORITY="$auth_file" \
    dotnet run --project "$repo_root/Wcl.PreviewHost/Wcl.PreviewHost.csproj" -- "${preview_args[@]}"
