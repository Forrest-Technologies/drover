#!/usr/bin/env bash
set -euo pipefail

publish_dir=${1:?publish directory is required}
output_dir=${2:?output directory is required}
version=${3:?version is required}
status=${4:-unsigned}

if [[ ! "$version" =~ ^([0-9]+\.[0-9]+\.[0-9]+)(-preview\.([0-9]+))?$ ]]; then
  echo "version must have the form 1.2.3 or 1.2.3-preview.1" >&2
  exit 1
fi
package_version=${BASH_REMATCH[1]}
if [[ -n "${BASH_REMATCH[3]:-}" ]]; then
  package_version="${package_version}~preview.${BASH_REMATCH[3]}"
fi
if [[ ! -x "$publish_dir/DroverHand.Native" ]]; then
  echo "the publish directory does not contain the DroverHand.Native executable" >&2
  exit 1
fi

temp=$(mktemp -d "${TMPDIR:-/tmp}/droverhand-linux-package.XXXXXX")
trap 'rm -r "$temp"' EXIT
root="$temp/root"
install -d "$root/DEBIAN" "$root/opt/droverhand" "$root/usr/bin" "$root/usr/share/applications" "$root/usr/share/icons/hicolor/512x512/apps"
cp -R "$publish_dir"/. "$root/opt/droverhand/"
chmod 0755 "$root/opt/droverhand/DroverHand.Native"
ln -s /opt/droverhand/DroverHand.Native "$root/usr/bin/droverhand"
install -m 0644 src/Shared/Web/icon-512.png "$root/usr/share/icons/hicolor/512x512/apps/droverhand.png"

cat > "$root/DEBIAN/control" <<EOF
Package: droverhand
Version: $package_version
Section: utils
Priority: optional
Architecture: amd64
Maintainer: Forrest Technologies
Depends: libfontconfig1, libgl1, libx11-6, libxcursor1, libxi6, libxinerama1, libxrandr2
Description: Native client for a self-hosted DroverHand server
EOF

cat > "$root/usr/share/applications/droverhand.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=DroverHand
Comment=Connect to a self-hosted DroverHand server
Exec=droverhand
Icon=droverhand
Terminal=false
Categories=Network;
EOF

mkdir -p "$output_dir"
package="$output_dir/droverhand-linux-x64-$version-$status.deb"
dpkg-deb --root-owner-group --build "$root" "$package"
dpkg-deb --info "$package" >/dev/null
printf '%s\n' "$package"
