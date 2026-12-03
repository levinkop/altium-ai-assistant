# Security

Please avoid publishing exploitable vulnerabilities or credentials in public
issues. If private vulnerability reporting is enabled on this repository, use
GitHub's **Security** tab and select **Report a vulnerability**. Otherwise,
contact the repository owner privately through a channel listed on their GitHub
profile. Include reproduction steps, affected versions, and potential impact;
do not include real credentials or confidential design files.

The MCP server can inspect and modify designs. It listens on localhost by
default and destructive-action approval is off by default. Credentials in
`MyDocuments\AltiumMCP\` are not stored in an encrypted vault. Protect that
directory, review provider settings, and keep backups of important designs.
