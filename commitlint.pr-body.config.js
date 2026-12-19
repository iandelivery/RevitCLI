const base = require('./commitlint.config.js');

module.exports = {
	...base,
	rules: {
		...base.rules,
		'body-max-line-length': [2, 'always', 200],
		'footer-max-line-length': [2, 'always', 200],
	},
};
