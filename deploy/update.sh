#!/usr/bin/env bash
# Cập nhật website trên VPS: kéo bản mới nhất của nhánh website.
set -euo pipefail
cd /var/www/garmentstock
git fetch --quiet origin website
git reset --hard --quiet origin/website
echo "Đã cập nhật: $(git log -1 --format='%h %s (%cd)' --date=format:'%d/%m/%Y %H:%M')"
