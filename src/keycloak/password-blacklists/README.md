# Common-password blocklist (task M3, ASVS V6.2.4)

`zelvo-common-passwords.txt` holds the 100,000 most common passwords of 12 to 128 characters
(Zelvo's password policy refuses shorter ones already), lower case, one per line, in the order of
the source list. Keycloak's `passwordBlacklist(zelvo-common-passwords.txt)` policy refuses them,
compared in lower case; the Keycloak image puts the file in `/opt/keycloak/data/password-blacklists/`.

Source: `xato-net-10-million-passwords.txt` from [SecLists](https://github.com/danielmiessler/SecLists)
(MIT License, copyright 2018 Daniel Miessler), the password list Mark Burnett released into the
public domain in 2015. Made by reading that list in order and keeping each entry that is printable
ASCII, 12 to 128 characters long and not seen before (after lower-casing), until 100,000 were kept.

The file is data, not secrets: these are publicly published passwords people must not choose.
