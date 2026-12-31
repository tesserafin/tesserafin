#!/usr/bin/env bash
# Runs install.sh with the real Docker and the published image, as a person would: from a pipe, in an empty
# folder. It needs that no container is named `tesserafin` on this machine.
set -euo pipefail

root="$(cd "$(dirname "$0")/../.." && pwd)"
work="$(mktemp -d)"
cd "${work}"

export TESSERAFIN_SOURCE="file://${root}"
listener=''

clean() {
  for folder in "${work}"/*/; do
    [ ! -e "${folder}docker-compose.yml" ] || docker compose --project-directory "${folder}" down -v >/dev/null 2>&1 || true
  done
  [ -z "${listener}" ] || kill "${listener}" 2>/dev/null || true
  chmod -R u+rwX "${work}"
  rm -rf "${work}"
}
trap clean EXIT

fail() { echo "FAIL: $1"; echo '--- what the script said:'; cat "${work}/said" "${work}"/*/start.log 2>/dev/null; exit 1; }
# `setsid` takes the terminal away: the script then has nobody to ask.
install() { setsid -w sh -s -- "$@" <"${root}/install.sh" >"${work}/said" 2>&1; }
says() { grep -qF -- "$1" "${work}/said" || fail "it does not say: $1"; }

echo 'a download that fails leaves nothing behind'
TESSERAFIN_IMAGE=localhost:1/none:1 install --dir home && fail 'it succeeded'
says 'The download failed.'
[ "$(ls -A home)" = 'media' ] || fail 'files are left'

echo 'the same command then works, beside a program that holds the ports 8096 and 8920'
python3 -I -c 'import socket, time
held = [socket.create_server(("0.0.0.0", port)) for port in (8096, 8920)]; time.sleep(600)' &
listener=$!
until (exec 3<>/dev/tcp/127.0.0.1/8920) 2>/dev/null; do
  kill -0 "${listener}" 2>/dev/null || fail 'the ports 8096 and 8920 could not be held'
  sleep 0.1
done
mkdir -p "it's \$HOME films/Dune"
chmod o+rX . "it's \$HOME films" "it's \$HOME films/Dune"
# What the shell exports is not what this script chose.
TESSERAFIN_PORT=8096 TESSERAFIN_HTTPS_PORT=8920 TESSERAFIN_MEDIA=/nowhere install --dir home --media "it's \$HOME films" || fail 'it failed'
address="$(sed -n 's/^    \(http:.*\)$/\1/p' said)"
[[ "${address}" == http://*:8097 ]] || fail "the address is '${address}'"
grep -qi '<title>Tesserafin' <<<"$(curl -fsSL "${address}")" || fail "${address} is not the web client"
grep -qF "\"LocalAddress\":\"${address}\"" <<<"$(curl -fsS "${address}/System/Info/Public")" || fail 'the server gives another address as its own'
[ "$(docker compose --project-directory home exec -T tesserafin ls /media)" = 'Dune' ] || fail 'the server does not see the films'
[ "$(docker inspect -f '{{.State.Status}} {{.RestartCount}}' tesserafin-discovery)" = 'running 0' ] || fail 'the home network is not answered'
says 'send port 443 of the router to port 8921, not to 8920.'
[ "$(docker port tesserafin 8920/tcp | head -1)" = '0.0.0.0:8921' ] || fail 'HTTPS does not have the port that it says'
! grep -qF 'may not read' said || fail 'it says that the films cannot be read'

echo 'a second installation is refused, and the first one is left alone'
install --dir home && fail 'it succeeded'
says 'There is an installation in home already (docker-compose.yml).'
install --dir other && fail 'it succeeded'
says 'A container is named tesserafin already.'
curl -fsS "${address}/health" >/dev/null || fail 'the first one no longer runs'
docker compose --project-directory home down -v >/dev/null 2>&1

echo 'settings that are in the folder already are left alone'
mkdir kept
echo mine >kept/.env
install --dir kept && fail 'it succeeded'
says 'There is an installation in kept already (.env).'
[ "$(ls -A kept) $(cat kept/.env)" = '.env mine' ] || fail 'the folder changed'

# A link that leads nowhere would be followed, and the file written elsewhere.
mkdir linked
ln -s "${PWD}/elsewhere.yml" linked/docker-compose.yml
install --dir linked && fail 'it succeeded'
says 'There is an installation in linked already (docker-compose.yml).'
[ ! -e elsewhere.yml ] || fail 'a file was written outside of the folder'

echo 'a port that is asked for and taken is an error'
install --dir asked --port 8096 && fail 'it succeeded'
says 'Port 8096 is not free.'

echo 'a folder that Docker cannot take is refused before anything is written'
mkdir 'a:b'
install --dir colon --media 'a:b' && fail 'it succeeded'
says 'no folder with a colon'
[ -z "$(ls -A colon)" ] || fail 'files are left'

echo 'films that the server may not read are said, with the way to mend it'
mkdir "it's closed"
chmod 700 "it's closed"
install --dir private --media "it's closed" --port 8921 || fail 'it failed'
[ "$(docker port tesserafin 8920/tcp | head -1)" = '0.0.0.0:8922' ] || fail 'HTTPS takes the port that was asked for'
says 'The server may not read'
bash -c "$(grep -F 'chmod -R' said)" || fail 'the command that it gives does not work'
docker compose --project-directory private exec -T tesserafin ls /media >/dev/null || fail 'the server still cannot read them'

echo PASS
