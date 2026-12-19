# Security policy

NetUse runs with administrator rights and sees all of your PC's network traffic, so security reports are taken seriously.

## Supported versions

Only the [latest release](https://github.com/ChaniduRathnayake/NetUse/releases/latest) gets security fixes. Please update before reporting.

## Reporting a vulnerability

**Please don't open a public issue for a security problem.**

Report it privately through GitHub: go to the [Security tab](https://github.com/ChaniduRathnayake/NetUse/security) and choose **Report a vulnerability**.

Please include:

- the NetUse version and your Windows version,
- what an attacker needs to start with (for example a program running as a normal user, a device on the same network, or a crafted file or packet),
- the steps to reproduce it and what happens,
- a proof of concept if you have one.

You should get a reply within 7 days. Once a fix is released, the issue will be published with credit to you, unless you'd rather stay anonymous.

## What counts

NetUse's threat model is described in the [Security section of the README](README.md#security). The most useful reports involve any of these:

- a program running **without** administrator rights using NetUse to gain administrator or SYSTEM rights (DLL loading, environment variables, the startup task, the data folder, the database, the installer),
- network traffic, a device on the network, a DNS name or a Wi-Fi name that can make NetUse run code, corrupt its data or inject content into its interface, alerts or reports,
- a way for the firewall rules, kill switch or app routing to fail open without any warning,
- NetUse sending data anywhere other than the services listed in the README.

Out of scope: attacks that already need administrator rights, and the SmartScreen warning on unsigned builds.
