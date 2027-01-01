#!/usr/bin/env bash
# Drives a .NET console UI inside tmux in WSL. Run from Git Bash on Windows.
# Usage: see SKILL.md or "tui.sh help".
set -euo pipefail
export MSYS_NO_PATHCONV=1 MSYS2_ARG_CONV_EXCL='*'

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$HERE/../../.." && pwd)"
# Override these to reuse the script for another app
PROJECT="${TUI_PROJECT:-src/LinuxCommanderEx.Tui/LinuxCommanderEx.Tui.csproj}"
NAME="$(basename "$PROJECT" .csproj)"
# Files copied to the working directory of the app on every start
RUNFILES="${TUI_RUNFILES:-appsettings.json}"

WORK="$(cygpath -m "${LOCALAPPDATA:?}")/Temp/claude-tui/$NAME"
SOCKET="claude-tui-$NAME"; SOCKET="${SOCKET//[^A-Za-z0-9-]/_}"

# Runs a script (stdin-free) in WSL; $T is the tmux command there
in_wsl() {
  local script="$1"; shift
  wsl ${TUI_DISTRO:+-d "$TUI_DISTRO"} -e bash -c "T='tmux -f /dev/null -L $SOCKET'; $script" tui "$@"
}

# Waits until the screen is non-blank and unchanged for 3 polls (max. ~10 s), then prints it
SETTLE='
settle() {
  local prev="" cur="" same=0 i
  for i in $(seq 50); do
    cur="$($T capture-pane -p -t app)" || return 1
    if [ -n "${cur//[[:space:]]/}" ] && [ "$cur" = "$prev" ]; then same=$((same+1)); else same=0; fi
    [ $same -ge 2 ] && break
    [ "$($T display -p -t app "#{pane_dead}")" = 1 ] && break
    prev="$cur"; sleep 0.15
  done
  printf "%s\n" "$cur"
}'

running() { in_wsl '$T has-session -t app 2>/dev/null'; }
need_running() { running || { echo "Not running. Use: tui.sh start" >&2; exit 1; }; }

report_exit() {
  local state
  state="$(in_wsl '$T display -p -t app "#{pane_dead} #{pane_dead_status}"')"
  if [[ "$state" == 1* ]]; then
    echo "[app exited, status ${state#1 }]"
    cat "$WORK/run/stderr.txt" 2>/dev/null || true
  fi
}

# Prints the changed lines compared to the last screen, or the new screen if most of it changed
show_diff() {
  local changed total
  changed="$(diff "$WORK/last.txt" "$WORK/new.txt" | grep -c '^>' || true)"
  total="$(wc -l <"$WORK/new.txt")"
  if cmp -s "$WORK/last.txt" "$WORK/new.txt"; then echo "[screen unchanged]"
  elif [ $((changed * 2)) -gt "$total" ]; then echo "[new screen]"; grep -v '^[[:space:]]*$' "$WORK/new.txt" || true
  else diff "$WORK/last.txt" "$WORK/new.txt" | grep '^[<>0-9]' || true; fi
  mv "$WORK/new.txt" "$WORK/last.txt"
  report_exit
}

cmd="${1:-help}"; [ $# -gt 0 ] && shift
case "$cmd" in
  build)
    mkdir -p "$WORK"
    # --artifacts-path keeps the Linux obj/bin out of the repository
    # Native AOT cannot be cross-compiled from Windows to Linux
    if ! dotnet publish "$(cygpath -m "$REPO")/$PROJECT" -r linux-x64 --self-contained \
        -c Debug -p:PublishAot=false -v q --nologo --artifacts-path "$WORK/artifacts" -o "$WORK/app" >"$WORK/build.log" 2>&1; then
      grep -E 'error|Fehler' "$WORK/build.log" | sort -u | head -20; exit 1
    fi
    echo "Build OK: $WORK/app" ;;

  start) # start [COLSxROWS] [app arguments...]
    size=100x30
    if [[ "${1:-}" =~ ^[0-9]+x[0-9]+$ ]]; then size="$1"; shift; fi
    [ -f "$WORK/app/$NAME" ] || { echo "Not built. Use: tui.sh build" >&2; exit 1; }
    in_wsl '$T kill-server 2>/dev/null || true'
    # Fresh working and home directory: the app stores settings and remote systems in ~/.linuxcommander
    rm -rf "${WORK:?}/run"; mkdir -p "$WORK/run/home"
    for f in $RUNFILES; do [ -f "$WORK/app/$f" ] && cp "$WORK/app/$f" "$WORK/run/"; done
    in_wsl "$SETTLE"'
      cd "$(wslpath -a "$1")/run" || exit 1; name=$2 cols=$3 rows=$4; shift 4
      # new-session does not always honor -x/-y, so resize before the app starts
      $T new-session -d -s app -x $cols -y $rows "sleep 30"
      $T set -g remain-on-exit on; $T set -g status off; $T set -g escape-time 10
      $T resize-window -t app -x $cols -y $rows
      args=""; [ $# -gt 0 ] && args="$(printf " %q" "$@")"
      $T respawn-pane -k -t app "HOME=\"\$PWD/home\" exec ../app/$name$args 2>stderr.txt"
      settle' "$WORK" "$NAME" "${size%x*}" "${size#*x}" "$@" >"$WORK/last.txt"
    cat "$WORK/last.txt"; report_exit ;;

  keys) # keys Down Enter F10 M-f C-c ...  (tmux key names); prints the changed lines
    need_running
    # tmux types unknown key names as text, so reject them here
    for k in "$@"; do
      [[ "$k" =~ ^([CMS]-)*(.|Up|Down|Left|Right|Enter|Escape|Tab|BTab|Space|BSpace|Home|End|PageUp|PageDown|PgUp|PgDn|IC|DC|F[1-9]|F1[0-2])$ ]] \
        || { echo "Unknown key: $k (use 'type' for text)" >&2; exit 1; }
    done
    in_wsl "$SETTLE"'
      for k in "$@"; do $T send-keys -t app "$k"; sleep 0.1; done; sleep 0.2; settle' "$@" >"$WORK/new.txt"
    show_diff ;;

  type) # type "literal text"
    need_running
    in_wsl "$SETTLE"'; $T send-keys -t app -l -- "$1"; sleep 0.2; settle' "$*" >"$WORK/new.txt"
    show_diff ;;

  click|drag) # click X Y [COUNT] | drag X1 Y1 X2 Y2  (1-based columns and rows)
    need_running
    in_wsl "$SETTLE"'
      # SGR mouse report: button (0 left, 32 left while moving), column, row, M press / m release
      mouse() { $T send-keys -t app -l "$(printf "\033[<%d;%d;%d%s" "$@")"; sleep 0.03; }
      if [ "$1" = click ]; then
        for i in $(seq "${4:-1}"); do mouse 0 $2 $3 M; mouse 0 $2 $3 m; done
      else
        x=$2 y=$3; mouse 0 $x $y M
        while [ $x != $4 ] || [ $y != $5 ]; do
          x=$((x + ($4 > x) - ($4 < x))); y=$((y + ($5 > y) - ($5 < y))); mouse 32 $x $y M
        done
        mouse 0 $x $y m
      fi
      sleep 0.3; settle' "$cmd" "$@" >"$WORK/new.txt"
    show_diff ;;

  wait) # wait TEXT [SECONDS]: waits until TEXT is on the screen
    need_running
    if in_wsl 'for i in $(seq $(( $2 * 5 ))); do
        $T capture-pane -p -t app | grep -qF -- "$1" && exit 0; sleep 0.2; done; exit 1' "$1" "${2:-10}"
    then echo "Found: $1"; else echo "TIMEOUT, not on screen: $1"; report_exit; exit 1; fi ;;

  screen) # screen [--color]
    need_running
    if [ "${1:-}" = --color ]; then in_wsl '$T capture-pane -e -p -t app'
    else in_wsl "$SETTLE"'; settle' >"$WORK/last.txt"; cat "$WORK/last.txt"; fi
    report_exit ;;

  stop) in_wsl '$T kill-server 2>/dev/null || true'; echo "Stopped" ;;

  *) echo "tui.sh build | start [COLSxROWS] [args] | keys KEY... | type TEXT | click X Y [COUNT] | drag X1 Y1 X2 Y2 | wait TEXT [SEC] | screen [--color] | stop" ;;
esac
