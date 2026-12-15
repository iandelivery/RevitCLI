const base = require('./commitlint.config.js');

module.exports = {
	...base,
	rules: {
		...base.rules,
		'body-max-line-length': [0],
		'footer-max-line-length': [0],
	},
};
