#!/bin/bash
# Double-click to start Patchbay on a Mac. Add --phone to open it to phones on your Wi-Fi.
cd "$(dirname "$0")" || exit 1

# A fresh .NET install is not always on the path yet.
DOTNET=$(command -v dotnet || true)
[ -z "$DOTNET" ] && [ -x /usr/local/share/dotnet/dotnet ] && DOTNET=/usr/local/share/dotnet/dotnet
if [ -z "$DOTNET" ] || ! "$DOTNET" --list-sdks | grep -qE '^[1-9][0-9]\.'; then
  echo "Patchbay needs the .NET 10 SDK (free, from Microsoft)."
  echo "Download it from https://dotnet.microsoft.com/download/dotnet/10.0, install it, then run this again."
  open "https://dotnet.microsoft.com/download/dotnet/10.0" 2>/dev/null
  read -r -p "Press Return to close. "
  exit 1
fi

URLS="http://localhost:5080"
if [ "$1" = "--phone" ]; then
  URLS="http://0.0.0.0:5080"
  IP=$(ipconfig getifaddr en0 2>/dev/null || ipconfig getifaddr en1 2>/dev/null)
  echo "On your phone, on the same Wi-Fi, open: http://$IP:5080"
fi

echo "Starting Patchbay. Your browser will open. Keep this window open, and press Control+C to stop."
"$DOTNET" run --project src/Patchbay --configuration Release -- --Urls "$URLS" || read -r -p "Patchbay stopped. Press Return to close. "
