'use strict';

const pass = summary => ({ status: 'pass', summary });
const fail = summary => ({ status: 'fail', summary });
const pending = summary => ({ status: 'pending', summary });
const skip = summary => ({ status: 'skip', summary });

function stripComments(text) {
	return String(text ?? '').replace(/<!--[\s\S]*?(-->|$)/g, '');
}

const DOC_FILE = /^doc\/|\.md$/i;

/** True when every changed file is documentation. */
function isDocsOnly(files) {
	return files.length > 0 && files.every(f => DOC_FILE.test(f.filename));
}

module.exports = { pass, fail, pending, skip, stripComments, isDocsOnly };
