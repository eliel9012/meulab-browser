const c = require('./auth').newCode(); console.log('Código de pareamento (vale 5 minutos, uma vez): ' + c.slice(0, 5) + '-' + c.slice(5));
