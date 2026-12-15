#!/bin/bash
# Creates a self-signed code signing identity called "Cypher Signing" in your login keychain.
# Run it once. After that, `make build` and `make dist` sign with it, so macOS remembers the
# Microphone and Accessibility permissions across rebuilds (ad hoc signatures change every build).
#
# macOS keys those permissions to the designated requirement: the bundle id plus the hash of
# this exact certificate. A new certificate, even with the same name, counts as a different app.
# The published releases are signed with the owner's "Cypher Signing"; a source builder who runs
# this script gets their own key under the same name, so their builds carry a different signature.
#
# The certificate is only good for signing apps you build yourself. macOS may ask for your login
# password once, to trust the certificate for code signing.
#
# Validity: codesign refuses to sign with an expired certificate, and a renewed certificate has
# a new hash, which would cost every user both permissions. So it is made to last about 22 years.
# 8000 days keeps the end date before 2050, where X.509 switches date formats (UTCTime to
# GeneralizedTime), to stay clear of any parser that handles only the first.
#
# An optional argument gives the identity another name:
#   scripts/make-signing-identity.sh "Some Other Signing"
set -euo pipefail

NAME="${1:-Cypher Signing}"
KEYCHAIN="$HOME/Library/Keychains/login.keychain-db"
DAYS=8000

if security find-certificate -c "$NAME" "$KEYCHAIN" >/dev/null 2>&1; then
  echo "\"$NAME\" already exists in the login keychain. Nothing to do."
  exit 0
fi

# Private key material only ever lives in this folder, readable by you alone, removed on exit.
umask 077
WORK="$(mktemp -d)"
chmod 700 "$WORK"
trap 'rm -rf "$WORK"' EXIT

cat > "$WORK/cert.cnf" <<EOF
[req]
distinguished_name = dn
x509_extensions = ext
prompt = no
[dn]
CN = $NAME
[ext]
basicConstraints = critical, CA:false
keyUsage = critical, digitalSignature
extendedKeyUsage = critical, codeSigning
subjectKeyIdentifier = hash
EOF

openssl req -x509 -newkey rsa:3072 -sha256 -nodes -days "$DAYS" \
  -keyout "$WORK/key.pem" -out "$WORK/cert.pem" -config "$WORK/cert.cnf" 2>/dev/null

# A throwaway password protects the bundle only while it is imported.
PASS="cypher-$(date +%s)-$RANDOM"
if ! openssl pkcs12 -export -legacy -inkey "$WORK/key.pem" -in "$WORK/cert.pem" \
     -name "$NAME" -out "$WORK/identity.p12" -passout "pass:$PASS" 2>/dev/null; then
  # LibreSSL (the macOS default openssl) has no -legacy flag and already uses compatible ciphers.
  openssl pkcs12 -export -inkey "$WORK/key.pem" -in "$WORK/cert.pem" \
    -name "$NAME" -out "$WORK/identity.p12" -passout "pass:$PASS"
fi

# -T lets codesign use the key without a keychain prompt on every build.
security import "$WORK/identity.p12" -k "$KEYCHAIN" -P "$PASS" -T /usr/bin/codesign

# Trust the certificate for code signing (asks for your password once).
security add-trusted-cert -r trustRoot -p codeSign -k "$KEYCHAIN" "$WORK/cert.pem"

SHA1="$(openssl x509 -in "$WORK/cert.pem" -noout -fingerprint -sha1 | cut -d= -f2 | tr -d :)"
EXPIRES="$(openssl x509 -in "$WORK/cert.pem" -noout -enddate | cut -d= -f2)"
echo "Created \"$NAME\" (SHA-1 $SHA1, valid until $EXPIRES)."
echo "'make build' and 'make dist' now sign with it."
