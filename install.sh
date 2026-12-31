#!/bin/sh
# Installs Tesserafin with Docker:
#
#   curl -fsSL https://raw.githubusercontent.com/tesserafin/tesserafin/master/install.sh | sh
#
# It asks where the films are, looks for a free port, starts the server and says its address. It writes in
# one new folder, ./tesserafin, and installs nothing else on the machine.
#
# Options, written after `sh -s --`:
#   --media PATH    the folder of the films and series    asked when it is missing
#   --dir PATH      the folder to make                    ./tesserafin
#   --port NUMBER   the port of the web page              8096, or the next free one
set -eu

# Where the Compose files come from. The tests give a folder of this repository, as a file:// address.
SOURCE="${TESSERAFIN_SOURCE:-https://raw.githubusercontent.com/tesserafin/tesserafin/master}"
GUIDE='https://github.com/tesserafin/tesserafin/blob/master/docs/container'

say() { printf '%s\n' "$@"; }
die() { printf '\nTesserafin is not installed. %s\n' "$*" >&2; exit 1; }

fetch() {
  if command -v curl >/dev/null 2>&1; then
    curl -fsSL "${SOURCE}/$1" -o "$2"
  else
    wget -qO "$2" "${SOURCE}/$1"
  fi || die "Could not download ${SOURCE}/$1."
}

# Docker itself says whether a port is free: it knows the machine it runs on, which can be another one.
port_is_free() {
  docker run --rm --entrypoint true -p "$1" "${image}" >/dev/null 2>&1
}

# The address of this machine on its home network, or nothing when it is not certain. Read from the default
# route, so that a VPN or the networks of Docker are not taken for it.
home_address() {
  case "$(uname -sr)" in
    *[Mm]icrosoft*) ;; # WSL: this Linux has an address that only Windows reaches.
    Darwin*)
      ipconfig getifaddr "$(route -n get default 2>/dev/null | awk '/interface:/ { print $2 }')" 2>/dev/null || true
      ;;
    *)
      device="$(ip -4 route show default 2>/dev/null | sed -n 's/.* dev \([^ ]*\).*/\1/p' | head -n 1)"
      [ -z "${device}" ] || ip -4 addr show dev "${device}" | sed -n 's/^ *inet \([0-9.]*\).*/\1/p' | head -n 1
      ;;
  esac
}

# A value of `.env` between single quotes is taken as it is, whatever it holds.
quoted() { printf "'%s'" "$(printf '%s' "$1" | sed "s/'/\\\\'/g")"; }

# The same for a command to type: a shell ends the quotes at an apostrophe, whatever is before it.
typed() { printf "'%s'" "$(printf '%s' "$1" | sed "s/'/'\\\\''/g")"; }

ask_media() {
  say '' 'Where are your films and series? Write the full path of the folder.' \
    'The server only reads it. Leave this empty to choose later.'
  while :; do
    printf '> '
    read -r media </dev/tty || media=''
    # shellcheck disable=SC2088 # the tilde is the one that was typed.
    case "${media}" in '~/'*) media="${HOME}/${media#??}" ;; esac
    [ -n "${media}" ] && [ ! -d "${media}" ] || return 0
    say "There is no folder ${media} on this machine."
  done
}

main() {
  dir='./tesserafin' media='' port=''
  while [ $# -gt 0 ]; do
    [ $# -gt 1 ] || die "$1 needs a value."
    case "$1" in
      --dir) dir="$2" ;;
      --media) media="$2" ;;
      --port) port="$2" ;;
      *) die "There is no option $1." ;;
    esac
    shift 2
  done

  # Compose prefers what the shell exports to what this script writes in .env.
  unset TESSERAFIN_MEDIA TESSERAFIN_PORT TESSERAFIN_HTTPS_PORT TESSERAFIN_URL TESSERAFIN_RENDER_GID TESSERAFIN_RENDER_DEVICE

  command -v docker >/dev/null 2>&1 \
    || die 'It needs Docker, which is not on this machine: https://docs.docker.com/engine/install/'
  docker compose version >/dev/null 2>&1 \
    || die 'It needs Docker Compose: https://docs.docker.com/compose/install/'
  docker info >/dev/null 2>&1 \
    || die 'Docker does not answer. Start it, or run this again with an account that may use it (sudo sh).'
  # Those are the files that this script writes, and removes when it fails.
  for file in docker-compose.yml docker-compose.override.yml .env; do
    # A link that leads nowhere does not exist for `-e`, and would be followed.
    ! { [ -e "${dir}/${file}" ] || [ -L "${dir}/${file}" ]; } \
      || die "There is an installation in ${dir} already (${file}). To change its version: ${GUIDE}/A6-versioning-and-upgrades.md"
  done
  ! docker container inspect tesserafin >/dev/null 2>&1 \
    || die 'A container is named tesserafin already. Remove it first: docker rm -f tesserafin'

  if [ -n "${media}" ]; then
    [ -d "${media}" ] || die "There is no folder ${media}."
  elif (: </dev/tty) 2>/dev/null; then
    ask_media
  fi

  mkdir -p "${dir}"
  cd "${dir}"
  dir="$(pwd)"
  if [ -n "${media}" ]; then
    media="$(cd "${OLDPWD}" && cd "${media}" && pwd)"
  else
    media="${dir}/media"
    mkdir -p "${media}"
  fi
  case "${media}" in *:*) die "Docker takes no folder with a colon in its path: ${media}" ;; esac

  # Written under other names until the server runs, so that a failure can simply be started again.
  trap 'rm -f docker-compose.yml docker-compose.override.yml .env' EXIT
  fetch docker-compose.yml docker-compose.yml

  image="$(docker compose config --images tesserafin)"
  say '' "Downloading ${image}..."
  docker pull -q "${image}" >/dev/null || die 'The download failed.'

  if [ -n "${port}" ]; then
    port_is_free "${port}:8096" || die "Port ${port} is not free."
  else
    port=8096
    until port_is_free "${port}:8096"; do
      port=$((port + 1))
      [ "${port}" -lt 8196 ] || die 'No port is free from 8096 to 8195. Choose one with --port.'
    done
  fi

  https=8920
  until [ "${https}" != "${port}" ] && port_is_free "${https}:8920"; do
    https=$((https + 1))
    [ "${https}" -lt 9020 ] || die 'No port is free from 8920 to 9019.'
  done

  address="$(home_address)"
  {
    printf 'TESSERAFIN_MEDIA=%s\n' "$(quoted "${media}")"
    printf 'TESSERAFIN_PORT=%s\n' "${port}"
    [ "${https}" = 8920 ] || printf 'TESSERAFIN_HTTPS_PORT=%s\n' "${https}"
    [ -z "${address}" ] || printf 'TESSERAFIN_URL=http://%s:%s\n' "${address}" "${port}"
    if [ -e /dev/dri/renderD128 ]; then
      printf 'TESSERAFIN_RENDER_GID=%s\n' "$(stat -c %g /dev/dri/renderD128)"
    fi
  } >.env
  [ ! -e /dev/dri/renderD128 ] || fetch docker-compose.vaapi.yml docker-compose.override.yml

  say 'Starting the server...'
  if ! docker compose up -d --wait --wait-timeout 300 >start.log 2>&1; then
    docker compose logs --no-log-prefix --tail 30 >>start.log 2>&1 || true
    docker compose down >/dev/null 2>&1 || true
    die "The server did not start. What it said is in ${dir}/start.log."
  fi
  rm -f start.log
  trap - EXIT

  say '' 'Tesserafin is running. Open this address in a browser to finish:' '' \
    "    http://${address:-localhost}:${port}"
  if [ -n "${address}" ]; then
    say '' "It works from any device of your home network. Most of them know it as http://tesserafin.local:${port} too."
  else
    say '' 'From another device, put the address of this machine in place of localhost.'
  fi
  if [ "${https}" != 8920 ]; then
    say '' "For the access from outside, send port 443 of the router to port ${https}, not to 8920."
  fi
  if ! docker compose exec -T tesserafin ls /media >/dev/null 2>&1; then
    say '' "The server may not read ${media}. To let it:" '' "    chmod -R o+rX $(typed "${media}")"
  fi
  say '' "To stop it: cd $(typed "${dir}") && docker compose down" \
    "To change a setting: ${dir}/.env, then docker compose up -d"
}

main "$@"
