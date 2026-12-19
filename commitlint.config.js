const LOCAL_PATH = new RegExp(
	[
		'[A-Za-z]:[\\\\/][^\\s`\'")]+',
		'(?:^|[\\s`\'"(=])dist[\\\\/][^\\s`\'")]*',
		'(?:^|[\\s`\'"(=])verify-[a-z-]*(?:scratch|evidence)[\\\\/][^\\s`\'")]*',
		'%(?:TEMP|TMP|LOCALAPPDATA|APPDATA)%',
		'\\$env:(?:TEMP|TMP|LOCALAPPDATA|APPDATA)',
		'(?:file|computer):///',
		'evidence root',
	].join('|'),
	'im',
);

const noLocalPaths = (parsed, when) => {
	const text = [parsed.header, parsed.body, parsed.footer].filter(Boolean).join('\n');
	const hit = LOCAL_PATH.exec(text);
	const valid = when === 'never' ? Boolean(hit) : !hit;
	return [
		valid,
		valid
			? ''
			: `"${hit[0].trim()}" exists only on the author's machine. Write the observed values and a reproduce recipe instead (no-local-paths)`,
	];
};

module.exports = {
	extends: ['@commitlint/config-conventional'],
	ignores: [
		commit => /^Merge /.test(commit),
		commit => /^chore: bump \S+ from \S+ to \S+/im.test(commit),
	],
	plugins: [{ rules: { 'no-local-paths': noLocalPaths } }],
	rules: {
		'no-local-paths': [2, 'always'],
		'header-max-length': [2, 'always', 200],
		'body-max-line-length': [2, 'always', 200],
		'footer-max-line-length': [2, 'always', 200],
	},
};
