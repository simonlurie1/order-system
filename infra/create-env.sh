#!/bin/sh
# Creates .env with random development secrets. Run once from the repository root.
# Needs openssl. On Windows run it in Git Bash, which includes it.
set -eu

if [ -e .env ]; then
  echo ".env already exists, nothing was changed." >&2
  exit 1
fi

umask 077
while IFS= read -r line; do
  case "$line" in
    JWT_PRIVATE_KEY=*)
      echo "JWT_PRIVATE_KEY=$(openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048 2>/dev/null | openssl base64 -A)" ;;
    [A-Z]*=*)
      echo "${line%%=*}=$(openssl rand -hex 16)" ;;
  esac
done < .env.example > .env

echo "Created .env. The demo users are alice@example.com and bob@example.com; their passwords are in the file."
